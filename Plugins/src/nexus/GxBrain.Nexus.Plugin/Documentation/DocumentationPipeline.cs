using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Documentation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Documentation
{
    /// <summary>
    /// Pipeline de documentación dirigido por el plugin (fases duras): en vez de pedirle al LLM
    /// que planifique y redacte el reporte entero (lo que en KBs grandes revienta el timeout),
    /// el plugin ejecuta una secuencia FIJA de pedidos mínimos — uno por grupo de secciones,
    /// cada uno con solo la porción de datos que esa sección necesita — y ensambla el .md con
    /// el modo append de save_kb_documentation. Cada request es de segundos; una sección que
    /// falla se reintenta sola sin tirar el resto.
    ///
    /// TROCEADO POR TAMAÑO (no por cantidad de objetos): cada sección que lista objetos de la
    /// solución (userObjects) puede recibir CUALQUIER cantidad — 1 o 10 millones — sin que el
    /// prompt crezca sin límite. Se parte la lista en bloques acotados a MaxCharsPerChunk y se
    /// hace UNA llamada al LLM por bloque (sesión aislada por bloque), concatenando los
    /// resultados. Ningún objeto se omite del reporte por tamaño de la KB — omitir objetos para
    /// que "entre" en un solo prompt haría el reporte mentiroso (bug reportado 2026-07-14 con
    /// una KB real de ~pocas decenas de objetos que ya reventaba el timeout en 3 intentos).
    /// </summary>
    public sealed class DocumentationPipeline
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(DocumentationPipeline));

        // Título de la sección opt-in de seguridad del técnico — fuente única de verdad (el
        // picker del chat en GxBrainCoordinator.Docs.cs la referencia para arrancarla destildada
        // y para saber cuándo el usuario la dejó afuera).
        public const string GamSectionTitle = "Seguridad y despliegue (GAM)";

        private const int MaxCharsPerChunk = 10000;

        // Bloques en simultáneo por sección: cada bloque ya es una sesión aislada (sessionId
        // distinto) y el mapa de sesiones de OpenCodeHttpClient ya usa lock — correr varios en
        // paralelo no pisa nada. El orden final del .md se preserva igual: los resultados se
        // guardan por índice de bloque y se ensamblan en orden al terminar el lote, sin importar
        // en qué orden respondió cada uno.
        private const int ParallelDegree = 5;

        private readonly ILlmRunner _llm;
        private readonly SessionContext _session;
        private readonly string _model;
        private readonly string _chatSessionId;
        private readonly string _language;   // "es"/"en"/"pt" — idioma en que se redacta el reporte
        private readonly Action<string> _post;                 // mensaje/tarjeta al panel
        private readonly Action<int, int, string> _thinking;   // indicador "pensando" (n, total, texto)
        private readonly Action<int> _applyTimeout;             // aplica el timeout configurado al runner del LLM
        private readonly int _timeoutSeconds;

        // Nombres de objetos (además de GAM/Control/Logs_Save/Logs_Session, siempre excluidos)
        // que el usuario tipeó en Ajustes ⚙ para sacar del reporte FUNCIONAL. Case-insensitive,
        // match exacto de nombre (no substring — a diferencia de GAM, acá el usuario elige
        // objetos puntuales por nombre real).
        private readonly HashSet<string> _excludedObjectNames;

        // Estilo de renderizado D2 elegido por el usuario al pedir el reporte (picker del chat) —
        // false = SVG normal (default), true = 'sketch' (dibujado a mano, ver D2Runner/--sketch).
        private readonly bool _sketch;

        // true (default) = insertar el marcador de animación en las secciones IsFlowSection; false
        // = no insertarlo nunca, esas mismas secciones quedan con líneas fijas (ver RunSection).
        private readonly bool _animate;

        // Efecto de sombra en las figuras — false (default), checkbox en la tarjeta del chat.
        private readonly bool _shadow;

        // Carpeta de esta corrida (docs/Reporte-{fecha_hora}/) — UNA sola vez por Run(), para
        // que funcional.html y tecnico.html de la misma corrida (llamadas SaveChunk separadas
        // por vista) queden juntos y no se mezclen con corridas anteriores/futuras.
        private readonly string _runFolder;

        public DocumentationPipeline(ILlmRunner llm, SessionContext session, string model,
            string chatSessionId, Action<string> post, Action<int, int, string> thinking = null,
            Action<int> applyTimeout = null, int timeoutSeconds = 300,
            IEnumerable<string> excludedObjectNames = null, bool sketch = false, bool animate = true,
            bool shadow = false, string language = "es")
        {
            _llm = llm;
            _session = session;
            _model = model;
            _language = language;
            _chatSessionId = chatSessionId ?? session.SessionId;
            _post = post ?? (_ => { });
            _thinking = thinking ?? ((n, t, msg) => { });
            // Sin este delegado, ILlmRunner (interfaz) no expone TimeoutSeconds y el pipeline
            // corre con lo que sea que haya quedado seteado en la instancia compartida del
            // cliente HTTP — el default de la clase es 300s, no el timeout configurado por el
            // usuario (bug real: reportó timeout a 300s con 520s configurado en Ajustes).
            _applyTimeout = applyTimeout ?? (_ => { });
            _timeoutSeconds = timeoutSeconds > 0 ? timeoutSeconds : 300;
            _excludedObjectNames = new HashSet<string>(
                (excludedObjectNames ?? Enumerable.Empty<string>())
                    .Select(n => (n ?? "").Trim())
                    .Where(n => n.Length > 0),
                StringComparer.OrdinalIgnoreCase);
            _sketch = sketch;
            _animate = animate;
            _shadow = shadow;
            _runFolder = "Reporte-" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
        }

        // ── Definición de secciones ─────────────────────────────────────────

        private sealed class Section
        {
            public string Title;                          // para el progreso en el panel
            public string Description;                     // qué información trae, para el picker del chat
            public string Spec;                            // instrucciones de redacción
            public string ItemsKey = "objetos";            // clave del array troceado en el JSON que ve el LLM
            public Func<JObject, JArray> Items;             // lista a trocear por tamaño (nunca se omite nada)
            public Func<JObject, JObject> Extras;           // campos fijos, iguales en todos los bloques (chico, no crece con la KB)

            // Secciones de SÍNTESIS GLOBAL (Resumen ejecutivo, Ficha técnica): necesitan ver TODA
            // la KB de una mirada para no contradecirse — trocear por objeto acá produce varios
            // resúmenes distintos e incoherentes entre sí (bug real 2026-07-14, KB HubContable2:
            // 3 resúmenes ejecutivos contradictorios, uno hasta con el país equivocado). Items acá
            // NO es la lista de objetos sino ModuleGroups(jo) — acotada por cantidad de MÓDULOS
            // (chica y estable), no por cantidad de objetos. Si aun así no entra en un bloque
            // (KB con muchísimos módulos), se hace un paso de "notas cortas" por bloque (Map) y
            // una última llamada que redacta la sección real a partir de esas notas (Reduce) —
            // esa última llamada SIEMPRE ve algo chico, sin importar la escala de la KB.
            public bool IsGlobalSynthesis;

            // Secciones de secuencia/proceso/dependencias — D2Renderer les agrega el efecto de
            // flujo (líneas animadas en el sentido de la flecha, ver D2FlowAnimator). Decisión
            // explícita del usuario 2026-07-15: NO todas las secciones, solo las que muestran un
            // flujo/dirección real (Flujos de trabajo, Arquitectura y dependencias) — el
            // diccionario de componentes y el modelo de datos quedan estáticos.
            public bool IsFlowSection;
        }

        // Reemplaza a MermaidRules (2026-07-15) — sintaxis D2 (d2lang), verificada corriendo
        // cada patrón contra el binario real d2.exe antes de escribir esta regla (no de memoria
        // ni de la documentación sola — ver knowledge/rag/d2-syntax-rag.md para el detalle
        // completo con ejemplos). D2 usa UN SOLO lenguaje (nodo→arista, anidado con llaves) para
        // todo tipo de diagrama — no hay una sintaxis distinta por tipo como en Mermaid, así que
        // la categoría de bug más común que tuvimos con Mermaid (confundir la sintaxis de un
        // tipo de diagrama con la de otro) no debería repetirse igual acá.
        // Idioma del reporte: una sola directiva de máxima prioridad en vez de traducir las
        // reglas de redacción/D2 a 3 idiomas — evita triplicar contenido técnico largo y es
        // consistente con la misma estrategia usada en SystemPromptBuilder para el chat.
        private static string LanguageDirective(string language)
        {
            if (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase))
                return "LANGUAGE: write the ENTIRE report (headings, prose, table contents, diagram labels/actors) IN ENGLISH. Keep GeneXus object/attribute/module names exactly as they are in the KB — never translate those.";
            if (string.Equals(language, "pt", StringComparison.OrdinalIgnoreCase))
                return "IDIOMA: escreva TODO o relatório (títulos, texto, conteúdo de tabelas, rótulos/atores de diagramas) EM PORTUGUÊS. Mantenha os nomes de objetos/atributos/módulos GeneXus exatamente como estão na KB — nunca traduza esses nomes.";
            return "IDIOMA: escribí TODO el reporte (títulos, texto, contenido de tablas, etiquetas/actores de diagramas) EN ESPAÑOL. Mantené los nombres de objetos/atributos/módulos GeneXus tal cual están en la KB — nunca traduzcas esos nombres.";
        }

        private const string D2Rules =
            "Diagramas SIEMPRE en bloques ```d2``` — PROHIBIDO el arte ASCII: toda representación " +
            "visual es D2 (d2lang), NUNCA Mermaid. D2 usa un único lenguaje nodo→arista con " +
            "anidamiento por llaves para TODO — no hay sintaxis distinta por tipo de diagrama. " +
            "CONEXIONES: 'A -> B' o 'A -> B: etiqueta'; 'A <-> B' bidireccional. CONTENEDORES: " +
            "anidar con llaves — 'grupo: { Nodo1: {} Nodo2: {} }' — NUNCA la palabra 'subgraph' " +
            "(eso es sintaxis de Mermaid, no existe en D2). " +
            "COLORES POR CAPA: declarar UNA vez al principio del diagrama un bloque 'classes: " +
            "{ nombreClase: { style.fill: \"#hex\" style.stroke: \"#hex\" } }' y aplicar con " +
            "'class: nombreClase' dentro de cada nodo — paleta: ui fill #ffe6cc stroke #ff6d00; " +
            "logica fill #fff3bf stroke #f08c00; datos fill #cfe8ff stroke #1c64f2; vistas fill " +
            "#d3f9d8 stroke #2f9e44; automatizacion fill #ffd8a8 stroke #e8590c; externos fill " +
            "#f1f3f5 stroke #868e96. " +
            "TABLAS ER (modelo de datos): 'tabla: { shape: sql_table  id: int {constraint: " +
            "primary_key}  campo: tipo }' — relación entre tablas con 'tablaA.columna -> " +
            "tablaB.columna', NUNCA solo el nombre de la tabla sin la columna. " +
            "CLASES UML (SDT/estructuras): 'Nombre: { shape: class  +Campo: tipo  " +
            "+Metodo(): tipo }' — prefijo '+' público, '-' privado, '#' protegido; una clave con " +
            "'(' es método (el valor es el tipo de retorno), sin '(' es un campo. " +
            "DIAGRAMAS DE SECUENCIA (flujos de trabajo): 'nombre: { shape: sequence_diagram  " +
            "Actor1  Actor2  Actor1 -> Actor2: mensaje }' — declarar los actores ANTES de la " +
            "primera conexión para fijar su orden; el orden de las líneas de conexión es el " +
            "orden real de la secuencia. " +
            "Inmediatamente después de CADA diagrama, un párrafo '**Cómo leerlo:**' explicando " +
            "qué representa cada símbolo (cajas, flechas, colores). " +
            "SALTO DE LÍNEA dentro de una etiqueta: usar '\\n' literal (en D2 SÍ es un salto real " +
            "— a diferencia de Mermaid, acá NO se usa '<br/>'). " +
            "TEXTO CON CARACTERES ESPECIALES en una etiqueta (dos puntos, comillas): encerrar " +
            "TODO el texto entre comillas dobles — 'A -> B: \"texto: con dos puntos\"'.";

        private const string WritingRules =
            "REGLAS DE FORMATO Y CONTENIDO: " +
            "(a) TABLAS: dentro de una celda markdown los saltos de línea van con <br> — JAMÁS " +
            "\\n literal ni saltos reales dentro de la celda (rompen la tabla); " +
            "(b) ESPECIFICIDAD: citar SIEMPRE los nombres, campos, condiciones, fórmulas y " +
            "valores REALES que aparecen en DATOS (ej: 'valida que el porcentaje esté entre 1 y " +
            "100', 'aplica escalones de 5%, 10% y 15%', 'llama a P_Impuesto con IVA 21%') — " +
            "PROHIBIDAS las frases genéricas sin detalle: 'registra la información', 'graba en " +
            "la base de datos', 'muestra los detalles', 'gestiona los datos'; si DATOS no da " +
            "detalle para algo, se dice 'sin lógica adicional' y punto; " +
            "(c) NEGOCIO PRIMERO, TÉCNICA COMO EVIDENCIA: toda descripción de un flujo, regla o " +
            "pantalla ABRE con el objetivo de negocio en lenguaje llano — qué logra, quién lo " +
            "dispara y por qué le importa a la organización (ej. 'Antes de habilitar la cuenta, " +
            "el sistema confirma que el cliente aprobó los términos y que el monto solicitado " +
            "está dentro de lo que puede otorgar sin autorización adicional') — y RECIÉN " +
            "DESPUÉS cita el dato técnico exacto de (b) como evidencia de esa afirmación de " +
            "negocio, nunca al revés; el nombre de variable, procedimiento o condición interna " +
            "JAMÁS es el sujeto de la oración ('el sistema valida que el monto no supere el " +
            "límite autorizado (&Monto <= &LimiteAutorizado)', no '&Monto se compara con " +
            "&LimiteAutorizado'); un lector de negocio que no sabe programar tiene que entender " +
            "QUÉ hace y POR QUÉ sin necesitar traducir la variable — la variable queda solo " +
            "como paréntesis de respaldo, nunca como la explicación en sí; " +
            "(d) RESPUESTA: escribí ÚNICAMENTE el markdown de las secciones pedidas — JAMÁS " +
            "preguntas de confirmación ('¿autorizás que...?', '¿continúo?', 'Would you like me " +
            "to...?'), JAMÁS anuncios de lo que vas a hacer ('Voy a generar...', 'I'll generate " +
            "...'). Esto ya está aprobado de antemano; cualquier otra respuesta se guarda TAL " +
            "CUAL en el archivo final, así que texto que no sea el markdown pedido rompe el " +
            "reporte.";

        // Regla exclusiva del reporte FUNCIONAL (RunSection la agrega SOLO cuando vista ==
        // "funcional", nunca en el técnico). No alcanza con excluir GAM/Control/Logs_Save/
        // Logs_Session como OBJETO de la lista de ítems (IsAlwaysExcludedFromFuncional ya lo
        // hace): un objeto de negocio real (ej. la pantalla de cambio de contraseña, o cualquier
        // procedimiento con una línea de logging de rutina) puede LLAMAR a GAM/Control/Logs_*
        // en su propio código, y el modelo, siguiendo la regla de citar datos reales, reproducía
        // el detalle igual (bug reportado 2026-07-14, KB HubContable2: primero apareció
        // GAMRepository con todo su detalle interno en el diagrama de CambioContraseña; después,
        // ya con GAM cubierto, siguió apareciendo Logs_Session — la misma clase de fuga, nunca
        // extendida más allá de GAM). Ninguno de estos es el objetivo de negocio del proyecto —
        // son infraestructura técnica (seguridad, auditoría/control interno, logging), y su
        // detalle va en el reporte TÉCNICO, aunque el objeto que los invoca sí sea de negocio
        // real. La lista de exclusión propia del usuario (Ajustes ⚙) entra con el mismo
        // tratamiento: ni siquiera se nombra si aparece como llamada dentro de otro objeto.
        private const string FuncionalSecurityExclusionRule =
            " ALCANCE DEL REPORTE FUNCIONAL — INFRAESTRUCTURA NO ES NEGOCIO: nada de lo " +
            "siguiente es el objetivo de negocio de la solución — es infraestructura técnica, " +
            "documentada en el reporte TÉCNICO, no en este: (1) autenticación/autorización (GAM, " +
            "GeneXus Access Manager, login, sesión, permisos — cualquier nombre que contenga " +
            "'GAM'); (2) cualquier objeto del módulo 'Control'; (3) logging/auditoría técnica " +
            "(cualquier nombre que contenga 'Logs_Save' o 'Logs_Session'). Si el código real de " +
            "un objeto de negocio llama a algo de las categorías (1), (2) o (3), en este reporte " +
            "JAMÁS nombrarlo ni detallar sus métodos, parámetros o ramas de error internas — ni " +
            "en diagramas, ni en tablas, ni en historias de usuario, ni en ningún otro lugar, " +
            "AUNQUE el objeto que lo llama sí sea de negocio real y esté incluido en DATOS. Si " +
            "esa interacción es imprescindible para entender el flujo de negocio, parafrasearla " +
            "en UN paso genérico que exprese el HECHO de negocio sin nombrar el mecanismo " +
            "técnico ni ningún identificador de esas categorías (ej. 'el usuario inicia sesión', " +
            "'el sistema registra la operación para auditoría'); si no es imprescindible, omitir " +
            "el paso directamente. NUNCA deben aparecer las palabras 'GAM', 'Control' (como " +
            "módulo/objeto técnico) ni 'Logs_Save'/'Logs_Session' en el markdown de este " +
            "reporte, ni como actor de un diagrama de secuencia D2, ni como texto.";

        // Instrucción para bloques 2..N de una sección troceada: la KB es grande y esa sección
        // se partió en varios pedidos al LLM — sin esto, cada bloque repetiría el título, los
        // diagramas de contexto y el "Cómo leerlo" ya escritos en el primer bloque.
        private const string ContinuationSuffix =
            " IMPORTANTE: esto es la CONTINUACIÓN de la misma sección para MÁS objetos (la KB es " +
            "grande y se partió en varios pedidos) — NO repitas el título de la sección, NO " +
            "repitas diagramas de contexto ya generados en el bloque anterior, NO repitas el " +
            "párrafo 'Cómo leerlo'. Escribí SOLO las filas de tabla / el contenido ADICIONAL para " +
            "los objetos de ESTE bloque, en el mismo formato que ya se venía usando.";

        // Paso "Map" de las secciones de síntesis global cuando ni siquiera ModuleGroups entra
        // en un bloque (KB con muchísimos módulos, caso extremo): NO se pide el resumen final acá
        // — eso produciría el mismo problema de N resúmenes contradictorios. Se pide solo una
        // nota corta y objetiva por bloque; el resumen real se redacta después, en un único paso
        // "Reduce" que ve todas las notas ya condensadas (siempre chico, sin importar la escala).
        private const string MapNotesSpec =
            "Con los datos de este bloque (grupos de módulo+tipo de objeto), escribí 2-4 líneas " +
            "EN TEXTO PLANO (sin títulos, sin encabezados markdown, sin diagramas) resumiendo " +
            "objetivamente qué hace cada grupo de este bloque según sus descripciones reales. Es " +
            "un insumo interno para redactar el reporte final después — NO es el reporte en sí.";

        // excludedObjectNames: nombres tipeados por el usuario en Ajustes (además de GAM/Control/
        // Logs_Save/Logs_Session, siempre excluidos) — null cuando se llama solo para metadata
        // del picker (Title/Description), donde Items nunca se invoca.
        private static List<Section> FuncionalSections(HashSet<string> excludedObjectNames) => new List<Section>
        {
            new Section
            {
                Title = "Resumen ejecutivo, alcance y contexto",
                Description = "Qué hace la solución en lenguaje de negocio y qué valor aporta, con " +
                              "un diagrama de contexto (el sistema, actores humanos y sistemas externos).",
                Spec  = "'# Documentación Funcional — {kb}' como título del documento, luego " +
                        "'## 1. Resumen ejecutivo y objetivo de negocio' (qué hace la solución y " +
                        "qué valor aporta, en lenguaje de negocio) y '## 2. Alcance y contexto' " +
                        "con un diagrama de contexto C4 nivel 1 (D2: el sistema al centro, " +
                        "actores humanos y sistemas externos alrededor). Basate en TODOS los " +
                        "módulos de DATOS para que el resumen cubra la solución COMPLETA, no solo " +
                        "una parte.",
                IsGlobalSynthesis = true,
                ItemsKey = "modulos",
                Items  = jo => ModuleGroups(jo),
                Extras = jo => SummaryExtras(jo)
            },
            new Section
            {
                Title = "Actores y módulos funcionales",
                Description = "Actores y sus casos de uso, módulos funcionales, matriz de " +
                              "trazabilidad (objetivo de negocio → módulo → objetos), entidades de " +
                              "negocio y catálogo de consultas/dashboards (KPIs).",
                Spec  = "REGLA VÁLIDA PARA TODA ESTA SECCIÓN (3, 4, 4.1, 4.2 y 4.3 por igual): si un " +
                        "Type=Table comparte nombre con un Type=Transaction del mismo nombre, es su " +
                        "tabla de almacenamiento automática — es LA MISMA entidad, listarla UNA sola " +
                        "vez (como Transaction) en CUALQUIER tabla/lista de esta sección, nunca dos " +
                        "filas separadas para el mismo nombre. " +
                        "'## 3. Actores y roles' con diagrama D2 de actores → casos de uso concretos " +
                        "(cada caso con el objeto que lo implementa, agrupados en contenedores por módulo); " +
                        "'## 4. Módulos funcionales' describiendo cada agrupación de objetos en " +
                        "lenguaje de negocio; '### 4.1 Matriz de trazabilidad' con tabla (Objetivo " +
                        "de negocio | Módulo | Objetos que lo implementan | Casos de uso) — el " +
                        "objetivo de negocio se redacta a partir de la descripción real del módulo " +
                        "y sus objetos, NUNCA inventar objetivos que no surjan de DATOS; si un " +
                        "módulo no tiene descripción suficiente, decir 'sin objetivo documentado'; " +
                        "'### 4.2 Entidades de negocio': tabla con los conceptos core del negocio, " +
                        "con su propósito real según description; '### 4.3 Consultas y reportes " +
                        "disponibles (KPIs)': tabla de los objetos Type=Query/Dashboard/QueryDashboard " +
                        "con su propósito — si no hay ninguno en DATOS, decir 'la solución no expone " +
                        "consultas/dashboards' (no inventar).",
                Items = jo => SlimObjects(jo, new[] { "name", "type", "description", "references", "module" }, excludedObjectNames)
            },
            new Section
            {
                Title = "Flujos de trabajo",
                Description = "Diagramas de secuencia de los procesos principales, con los datos " +
                              "reales que viajan entre objetos, derivados del código real.",
                IsFlowSection = true,
                Spec  = "'## 5. Flujos de trabajo': por cada proceso principal de ESTE bloque, " +
                        "1-2 oraciones EN LENGUAJE DE NEGOCIO antes del diagrama explicando qué " +
                        "logra el proceso y por qué (ver regla (c) de FORMATO Y CONTENIDO), " +
                        "seguidas del diagrama de secuencia D2 (shape: sequence_diagram — ver " +
                        "D2Rules). Derivarlo del source, events y rules reales " +
                        "— con las condiciones y cálculos concretos, no pasos genéricos — pero " +
                        "las etiquetas de los mensajes/Note van en lenguaje de negocio con el " +
                        "dato técnico entre paréntesis como respaldo (ej. 'Valida límite " +
                        "autorizado (&Monto <= &LimiteAutorizado)', NUNCA solo '&Monto <= " +
                        "&LimiteAutorizado' o el nombre crudo de la variable como si fuera la " +
                        "explicación completa).",
                Items = jo => SlimObjects(jo, new[] { "name", "type", "source", "events", "rules", "references" }, excludedObjectNames)
            },
            new Section
            {
                Title = "Casos de uso y pantallas",
                Description = "Tabla de casos de uso, historias de usuario en formato " +
                              "Given-When-Then, y wireframes (mockups) de cada pantalla real.",
                Spec  = "'## 6. Casos de uso': tabla (actor, objetivo, pasos con <br> entre " +
                        "paso y paso, condición de éxito) con los casos de ESTE bloque; " +
                        "'### 6.1 Historias de usuario (Given-When-Then)': por cada caso principal, " +
                        "una historia formato 'Como [actor], quiero [acción] para [beneficio]' " +
                        "seguida de 1-3 criterios de aceptación Given/When/Then derivados de las " +
                        "condiciones y validaciones REALES en source/rules/events (ej: 'Given " +
                        "porcentaje fuera de 1-100, When ejecuta, Then devuelve error') — NUNCA " +
                        "inventar criterios que no surjan de una condición real en DATOS; " +
                        "'## 7. Pantallas (wireframes)': por cada pantalla con formLayout, un " +
                        "wireframe en D2 (contenedor = la pantalla, nodos = zonas y " +
                        "controles reales del formLayout con sus captions) — NUNCA ASCII. " +
                        "SINTAXIS OBLIGATORIA de cada nodo (sin excepción, así rompe menos): " +
                        "ID: { label: \"texto\" } — el texto SIEMPRE entre comillas dobles; " +
                        "DENTRO de esas comillas NO usar comillas dobles ni backslash " +
                        "(parafrasear en vez de citar literal); el ID del " +
                        "nodo es una palabra simple sin espacios ni tildes (btnGuardar, no " +
                        "\"Botón Guardar\"). Un nodo por control relevante, no uno por cada " +
                        "atributo del XML — resumir.",
                Items = jo => SlimObjects(jo, new[] { "name", "type", "description", "formLayout", "events", "source", "rules" }, excludedObjectNames)
            },
            new Section
            {
                Title = "Reglas de negocio y glosario",
                Description = "Tabla con cada regla/validación de negocio real (rangos, fórmulas, " +
                              "umbrales), los mensajes de error que ve el usuario, y un glosario de " +
                              "términos del dominio.",
                Spec  = "'## 8. Reglas de negocio': tabla con CADA regla real encontrada en " +
                        "source/rules/events de ESTE bloque (validaciones con sus rangos, " +
                        "fórmulas con sus valores, condiciones con sus umbrales), en lenguaje de " +
                        "negocio pero con los números y campos concretos; '### 8.1 Manejo " +
                        "funcional de errores': tabla (Objeto | Condición que lo dispara | " +
                        "Mensaje que ve el usuario) con cada mensaje de error/aviso real " +
                        "encontrado en userMessages o en literales tipo 'Error: ...' dentro de " +
                        "source/rules — citar el mensaje textual EXACTO; si un objeto no expone " +
                        "ningún mensaje al usuario ante fallos, no incluirlo en la tabla (no " +
                        "inventar); '## 9. Glosario' de términos del dominio que aparezcan en " +
                        "ESTE bloque.",
                Items = jo => SlimObjects(jo, new[] { "name", "type", "description", "source", "rules", "userMessages" }, excludedObjectNames)
            }
        };

        private static List<Section> TecnicaSections() => new List<Section>
        {
            new Section
            {
                Title = "Ficha técnica y contexto",
                Description = "Datos generales de la KB (total de objetos, módulos instalados, " +
                              "patrones/extensiones detectados) y diagrama de contexto técnico.",
                Spec  = "'# Documentación Técnica — {kb}' como título del documento, luego " +
                        "'## 1. Ficha técnica' (tabla: KB, total de objetos, objetos de la " +
                        "solución, módulos instalados) — usar SIEMPRE totalObjects y " +
                        "excludedInstalled.total EXACTOS de DATOS, sin redondear ni inventar otro " +
                        "número; si detectedPatterns trae algo, agregar fila 'Patrones/extensiones " +
                        "detectados' listándolos (K2BTools, WorkWithPlus, etc.), sin inventar " +
                        "ninguno que no esté en DATOS; si viene vacío, omitir esa fila; y '## 2. " +
                        "Contexto técnico' con diagrama C4 nivel 1 técnico (sistema, actores " +
                        "técnicos, sistemas externos). Basate en TODOS los grupos de DATOS para " +
                        "que la ficha cubra la solución COMPLETA, no solo una parte.",
                IsGlobalSynthesis = true,
                ItemsKey = "modulos",
                Items  = jo => ModuleGroups(jo),
                Extras = jo => SummaryExtras(jo, new[] { "detectedPatterns" })
            },
            new Section
            {
                Title = "Arquitectura, dependencias e interacción",
                Description = "Diagrama de dependencias entre objetos y entre módulos, y diagrama " +
                              "de interacción con los datos que fluyen según los parámetros reales.",
                IsFlowSection = true,
                Spec  = "'## 3. Arquitectura y dependencias': diagrama D2 de dependencias con " +
                        "nombres reales (conexiones etiquetadas 'llama'/'usa SDT'/'carga DP', " +
                        "agrupados en contenedores por " +
                        "capa) y diagrama D2 de INTERACCIÓN con la información que fluye según los " +
                        "parm() de rules (conexiones etiquetadas 'entrada -> salida') para ESTE bloque; '### 3.1 " +
                        "Arquitectura de módulos' (SOLO en el primer bloque de esta sección): " +
                        "insertar el bloque D2 de moduleDependencyDiagram TAL CUAL viene (ya " +
                        "armado en código, no redactar de nuevo) seguido de su 'Cómo leerlo'; si " +
                        "moduleDependencyDiagram es null, decir 'la solución no depende de " +
                        "módulos instalados adicionales'.",
                Items  = jo => SlimObjects(jo, new[] { "name", "type", "references", "rules" }),
                Extras = jo =>
                {
                    var e = new JObject();
                    if (jo["moduleDependencyDiagram"] != null) e["moduleDependencyDiagram"] = jo["moduleDependencyDiagram"];
                    return e;
                }
            },
            new Section
            {
                Title = "Modelo de datos (MER)",
                Description = "Diagrama entidad-relación (tablas, atributos, claves primarias/" +
                              "foráneas) y diccionario de datos de todas las tablas de la solución.",
                Spec  = "'## 4. Modelo de datos': tablas D2 (shape: sql_table) con las entidades de ESTE bloque " +
                        "(atributos PK/FK, relaciones referencesTo etiquetadas) y tabla-diccionario " +
                        "de esas tablas. Si dataModel está vacío, indicar que la KB no define tablas.",
                ItemsKey = "dataModel",
                Items = jo => (jo["dataModel"] as JArray) ?? new JArray()
            },
            new Section
            {
                Title = "Servicios REST",
                Description = "Tabla de endpoints REST expuestos por la solución: rutas, métodos, " +
                              "parámetros y códigos de respuesta.",
                Spec  = "'## 5. Especificación de servicios REST': tabla por endpoint de ESTE " +
                        "bloque (path, métodos, parámetros con su ubicación, códigos de " +
                        "respuesta). Si no hay servicios, indicarlo en una línea.",
                ItemsKey = "restServices",
                Items = jo => (jo["restServices"] as JArray) ?? new JArray()
            },
            new Section
            {
                Title = "Diccionario de componentes",
                Description = "Detalle de cada objeto (parámetros, propósito específico), manejo " +
                              "de excepciones, procesos batch/asíncronos, puntos de extensión " +
                              "(User Controls/External Objects) y uso de Business Components.",
                Spec  = "'## 6. Diccionario de componentes': tabla de los objetos de ESTE bloque " +
                        "(objeto, tipo, parámetros según parm() de rules, y propósito ESPECÍFICO " +
                        "derivado del source: qué calcula/valida/decide con sus condiciones y " +
                        "valores concretos — no 'gestiona X'). Diagrama D2 (shape: class) con las estructuras de " +
                        "datos y sus miembros tipados si las hay; '### 6.1 Manejo de excepciones': " +
                        "tabla (Objeto | Condición validada | Cómo se comunica el error) derivada " +
                        "de userMessages y de los literales 'Error: ...'/validaciones en " +
                        "source/rules — describir el mecanismo REAL encontrado (ej: 'variable de " +
                        "salida con texto de error', 'msg() al usuario'); si DATOS no muestra " +
                        "ningún framework de logging/excepciones (Log4net, Application Insights, " +
                        "try/catch), decir explícitamente 'no se detectó un mecanismo de logging o " +
                        "manejo de excepciones estructurado; los errores se comunican por " +
                        "variables/mensajes de salida' — PROHIBIDO inventar el uso de un framework " +
                        "que no aparezca en DATOS; '### 6.2 Procesos batch/asíncronos': listar los " +
                        "objetos de ESTE bloque con usesSubmit=true como 'dispara ejecución " +
                        "asíncrona (.Submit) de otro proceso'; si ninguno lo usa, decir 'no se " +
                        "detectaron procesos batch/asíncronos (.Submit) en este bloque'; '### 6.3 " +
                        "Puntos de extensión (User Controls / External Objects)': tabla de los " +
                        "objetos Type=UserControl o Type=ExternalObject de ESTE bloque con su " +
                        "descripción; si no hay ninguno, decir 'no hay User Controls ni External " +
                        "Objects en este bloque'; '### 6.4 Uso de Business Components': para cada " +
                        "WebPanel/Panel de ESTE bloque, según sus 'references', indicar si llama a " +
                        "un objeto Type=BusinessComponent (✅ usa BC) o si sus references solo " +
                        "apuntan a un Type=Transaction directamente (⚠️ acceso directo a " +
                        "Transacción) — basarse ÚNICAMENTE en los tipos reales listados en DATOS, " +
                        "sin inventar la relación; si no hay pantallas de actualización en este " +
                        "bloque, omitir esta subsección.",
                Items = jo => SlimObjects(jo, new[] { "name", "type", "description", "source", "rules", "userMessages", "usesSubmit", "references" })
            },
            new Section
            {
                // Ítem PROPIO del picker (no agrupado con calidad/actividad): así el usuario puede
                // destildar SOLO el detalle de seguridad/GAM del reporte técnico sin llevarse
                // también las métricas de calidad y la actividad reciente (antes era una sola
                // sección con las tres cosas juntas — pedido explícito 2026-07-14, KB HubContable2:
                // GAM necesita ser un checkbox aparte en el picker, no viene incluido en el
                // funcional bajo ningún concepto, que ya lo excluye siempre vía ExcludeGam).
                Title = GamSectionTitle,
                Description = "Seguridad/GAM detectado (framework de autenticación/autorización " +
                              "usado por la solución) y resumen de módulos instalados usados.",
                Spec  = "'## 7. Seguridad y despliegue' (según frameworkUsed: GAM u otros; si no " +
                        "hay datos, decir que la solución no usa ningún framework de seguridad " +
                        "detectado) y resumen de excludedInstalled en una línea por módulo.",
                Items = jo => new JArray(),
                Extras = jo => new JObject
                {
                    ["frameworkUsed"]     = new JArray((jo["frameworkUsed"] as JArray ?? new JArray())
                        .Select(f => (string)f["name"]).Where(n => n != null)),
                    ["excludedInstalled"] = jo["excludedInstalled"]
                }
            },
            new Section
            {
                Title = "Calidad del modelo y actividad reciente",
                Description = "Métricas de calidad del modelo (objetos más referenciados, " +
                              "huérfanos, tamaño/complejidad) y actividad reciente de la KB.",
                Spec  = "'## 8. Calidad del modelo': ANTES de las tablas (SOLO en el primer " +
                        "bloque), un párrafo '**Cómo leer esta sección:**' explicando que fan-in = " +
                        "cantidad de objetos que referencian a este (fan-in alto = objeto " +
                        "crítico/reutilizado, tocarlo con cuidado porque impacta en cadena), " +
                        "fan-out = cantidad de objetos a los que este referencia (fan-out alto = " +
                        "objeto coordinador/complejo, candidato a revisar si el número es " +
                        "exagerado), huérfano = objeto sin fan-in ni fan-out (posible código " +
                        "muerto o desconectado del resto), y tamaño/complejidad (líneas de código " +
                        "y puntos de decisión If/For Each/Case/While) = cuanto más grande, más " +
                        "difícil de mantener y más candidato a dividir. Luego (SOLO en el primer " +
                        "bloque) tablas de más referenciados (mayor fan-in), más dependencias " +
                        "(mayor fan-out) y huérfanos según metrics.orphans (lista recortada a 50 " +
                        "— si metrics.orphansTotal es mayor a la cantidad de filas mostradas, " +
                        "agregar 'y N más' con la diferencia), y objetos sin description según " +
                        "sinDescription (mismo recorte, usar sinDescriptionTotal para el 'y N " +
                        "más'); '### 8.1 Tamaño y complejidad' con las filas de complexitySummary " +
                        "de ESTE bloque ordenadas de mayor a menor líneas, marcando como " +
                        "'candidato a revisar' los que superen ~80 líneas o 8 puntos de decisión " +
                        "(umbral orientativo, aclararlo así); '## 9. Actividad reciente' (SOLO en " +
                        "el primer bloque): tabla de recentActivity.",
                ItemsKey = "complexitySummary",
                Items = jo => new JArray(UserObjects(jo)
                    .Where(o => o["complexity"] != null)
                    .Select(o => new JObject
                    {
                        ["name"]           = o["name"],
                        ["type"]           = o["type"],
                        ["lines"]          = o["complexity"]["Lines"],
                        ["decisionPoints"] = o["complexity"]["DecisionPoints"]
                    })),
                // Bug real 2026-07-14 (KB HubContable2): 'frameworkUsed' crudo (objetos completos,
                // no solo nombres) midió 194.000 caracteres él solo — el 70% de un prompt de
                // 279KB — porque acá, a diferencia de SummaryExtras, se pasaba la lista completa
                // sin resumir. 'orphans' y 'sinDescription' tampoco tenían límite (crecen con la
                // cantidad de objetos de la KB). Los tres se acotan acá igual que mostReferenced/
                // mostDependencies (ya capados a 10 en GenerateKbDocumentationTool).
                Extras = jo =>
                {
                    var origMetrics = jo["metrics"] as JObject;
                    var origOrphans = origMetrics?["orphans"] as JArray ?? new JArray();
                    var slimMetrics = origMetrics != null ? (JObject)origMetrics.DeepClone() : new JObject();
                    slimMetrics["orphans"] = new JArray(origOrphans.Take(50));
                    slimMetrics["orphansTotal"] = origOrphans.Count;

                    var sinDesc = UserObjects(jo)
                        .Where(o => string.IsNullOrWhiteSpace((string)o["description"]))
                        .Select(o => (string)o["name"]).ToList();

                    return new JObject
                    {
                        ["metrics"]            = slimMetrics,
                        ["recentActivity"]     = jo["recentActivity"],
                        ["sinDescription"]     = new JArray(sinDesc.Take(50)),
                        ["sinDescriptionTotal"] = sinDesc.Count
                    };
                }
            }
        };

        // ── Ejecución ───────────────────────────────────────────────────────

        /// <summary>Títulos de sección disponibles para una vista — para el picker de secciones del chat.</summary>
        public static List<string> SectionTitles(string vista) =>
            (vista == "funcional" ? FuncionalSections(null) : TecnicaSections())
            .Select(s => s.Title).ToList();

        /// <summary>Título + descripción de cada sección — para el picker del chat (qué información trae cada una).</summary>
        public static List<(string Title, string Description)> SectionInfo(string vista) =>
            (vista == "funcional" ? FuncionalSections(null) : TecnicaSections())
            .Select(s => (s.Title, s.Description)).ToList();

        /// <summary>
        /// which: "funcional" | "tecnico" | "ambos". selectedTitles: opcional, título→conjunto de
        /// secciones elegidas por vista (del picker del chat); null = todas las secciones (comportamiento
        /// de siempre, usado también por el MCP/Terminal que no pasa por el picker).
        /// </summary>
        public void Run(string which, IReadOnlyDictionary<string, HashSet<string>> selectedTitles = null)
        {
            bool funcional = which == "funcional" || which == "ambos";
            bool tecnico   = which == "tecnico"   || which == "ambos";
            HashSet<string> selFuncional = selectedTitles != null && selectedTitles.TryGetValue("funcional", out var sf) ? sf : null;
            HashSet<string> selTecnico   = selectedTitles != null && selectedTitles.TryGetValue("tecnico", out var st) ? st : null;
            if (funcional) RunView("funcional", selFuncional);
            if (tecnico)   RunView("tecnico", selTecnico);
            _post("✅ Documentación completa. Los archivos (.md y .html con visor) quedaron " +
                  "en web/GxBrain/docs del environment.");
        }

        private void RunView(string vista, HashSet<string> selectedTitles = null)
        {
            var kbName = System.IO.Path.GetFileName(
                (_session.KbPath ?? "KB").TrimEnd('\\', '/'));
            _post($"📄 Reporte {vista}: extrayendo metadata de la KB…");

            // Una sola extracción completa para ambas vistas: el pipeline rebana por sección,
            // así cada pedido al LLM lleva SOLO los campos de esa sección (y trocea por tamaño
            // dentro de la sección si hace falta — ver ChunkBySize).
            var payload = GetPayload();
            if (payload == null)
            {
                _post($"❌ Reporte {vista}: no se pudo extraer la metadata de la KB.");
                return;
            }

            var allSections = vista == "funcional" ? FuncionalSections(_excludedObjectNames) : TecnicaSections();
            // Filtro del picker del chat: solo las secciones que el usuario tildó. Si viene null,
            // se documenta todo (comportamiento previo, y el que usa el MCP/Terminal).
            var sections = selectedTitles == null
                ? allSections
                : allSections.Where(s => selectedTitles.Contains(s.Title)).ToList();
            if (sections.Count == 0)
            {
                _post($"⚠️ Reporte {vista}: no se seleccionó ninguna sección — se omite.");
                return;
            }

            // Destildar 'Seguridad y despliegue (GAM)' en el picker no debe sacar SOLO esa
            // sección — debe sacar a GAM de TODO el técnico (dependencias, calidad del modelo,
            // huérfanos, actividad reciente), donde aparecía igual porque esas secciones nunca
            // filtraban por nombre (bug reportado 2026-07-14, KB HubContable2: se destildó GAM
            // y igual apareció en el resto del reporte). selectedTitles == null (MCP/Terminal,
            // sin picker) preserva el comportamiento de siempre: todo incluido.
            bool gamExcludedTecnico = vista == "tecnico" && selectedTitles != null
                                      && !selectedTitles.Contains(GamSectionTitle);

            // Precalcular TODOS los bloques de TODAS las secciones antes de arrancar: sin esto,
            // el indicador de progreso solo sabría "sección X/Y" y una sección con muchos
            // bloques (KB grande) se quedaría clavada en el mismo número un buen rato. Con el
            // total real de pasos (secciones × bloques), el chat muestra progreso granular
            // tipo "paso 7/40" en vez de "sección 2/6" quieto durante minutos.
            var itemsBySection  = new JArray[sections.Count];
            var extrasBySection = new JObject[sections.Count];
            var chunksBySection = new List<JArray>[sections.Count];
            var stepsBySection  = new int[sections.Count];
            int totalSteps = 0;
            for (int i = 0; i < sections.Count; i++)
            {
                itemsBySection[i]  = sections[i].Items?.Invoke(payload) ?? new JArray();
                extrasBySection[i] = sections[i].Extras?.Invoke(payload);
                if (gamExcludedTecnico)
                {
                    itemsBySection[i] = (JArray)StripGam(itemsBySection[i]);
                    if (extrasBySection[i] != null)
                        extrasBySection[i] = (JObject)StripGam(extrasBySection[i]);
                }
                chunksBySection[i] = ChunkBySize(itemsBySection[i], MaxCharsPerChunk);
                // Síntesis global con más de un bloque: N pasos de notas (Map) + 1 paso final
                // que redacta la sección real (Reduce) — nunca menos de 1 paso en total.
                stepsBySection[i] = sections[i].IsGlobalSynthesis && chunksBySection[i].Count > 1
                    ? chunksBySection[i].Count + 1
                    : Math.Max(1, chunksBySection[i].Count);
                totalSteps += stepsBySection[i];
            }
            Log.Info($"[Docs] {vista}: {sections.Count} secciones, {totalSteps} paso(s) totales " +
                     $"({string.Join(", ", sections.Select((s, i) => $"{s.Title}={stepsBySection[i]}"))})");

            var stepDoneBox = new int[] { 0 };
            for (int i = 0; i < sections.Count; i++)
            {
                var s = sections[i];
                var chunks = chunksBySection[i];
                var extras = extrasBySection[i];

                string finalMd;
                if (s.IsGlobalSynthesis && chunks.Count > 1)
                {
                    // Map: una nota corta y objetiva por bloque de módulos (nunca el resumen
                    // final) — evita que cada bloque "adivine" el resumen completo de la KB
                    // viendo solo una porción y termine contradiciendo a los demás. En paralelo
                    // acotado igual que el camino normal.
                    var noteResults = RunChunksParallel(vista, kbName, s, i, chunks, null, MapNotesSpec,
                        useContinuation: false, stepDoneBox, totalSteps, "notas");
                    var notes = noteResults.Where(n => n != null).ToList();

                    // Reduce: una sola llamada final, chica (son notas ya condensadas, no la
                    // KB cruda), que redacta la sección real completa.
                    stepDoneBox[0]++;
                    var stepDone = stepDoneBox[0];
                    _thinking(stepDone, totalSteps, $"Reporte {vista} — {s.Title} (síntesis final)");
                    Log.Info($"[Docs] {vista} paso {stepDone}/{totalSteps}: {s.Title} (síntesis final, {notes.Count} nota(s))");

                    var reduceData = extras != null ? (JObject)extras.DeepClone() : new JObject();
                    reduceData["notasPorGrupoDeModulos"] = new JArray(notes);
                    var reduceMd = RunSection(vista, kbName, s, i, chunks.Count, s.Spec, reduceData.ToString(Formatting.None));
                    finalMd = reduceMd ?? $"## {s.Title}\n\n_(Sección no generada: el modelo no respondió. " +
                                           $"Reintentar con /docs {vista})_";
                }
                else
                {
                    var results = RunChunksParallel(vista, kbName, s, i, chunks, extras, s.Spec,
                        useContinuation: true, stepDoneBox, totalSteps, "bloque");
                    var mdParts = new List<string>();
                    for (int c = 0; c < chunks.Count; c++)
                    {
                        if (results[c] != null)
                        {
                            mdParts.Add(results[c]);
                        }
                        else
                        {
                            // Nunca omitir en silencio: si el modelo no respondió para este
                            // bloque, el reporte tiene que decirlo explícitamente y listar qué
                            // quedó afuera (mentir por omisión es peor que avisar del hueco).
                            var names = string.Join(", ",
                                chunks[c].Select(o => (string)o["name"] ?? o.ToString(Formatting.None))
                                         .Where(n => !string.IsNullOrEmpty(n)));
                            mdParts.Add($"_(No se pudo generar contenido para: {names} " +
                                        $"— el modelo no respondió tras varios intentos. " +
                                        $"Reintentar con /docs {vista})_");
                        }
                    }
                    finalMd = string.Join("\n\n", mdParts);
                }

                SaveChunk(vista, finalMd, createNew: i == 0, isFinal: i == sections.Count - 1, totalSteps);
            }
            _post($"📄 Reporte {vista} guardado.");
        }

        // Ejecuta los bloques de una sección con concurrencia acotada (ParallelDegree a la vez).
        // Devuelve los resultados EN EL ORDEN ORIGINAL de los bloques (por índice, no por orden
        // de llegada) — el ensamblado final del .md no se entera de que corrieron en paralelo.
        // stepDoneBox es un int[1] (no se puede capturar un parámetro `ref` dentro de una lambda
        // en C#) protegido por lock para el contador de progreso compartido entre hilos.
        //
        // NO usa Parallel.For: RunSection → ...PostJson hace 'PostJsonAsync(...).GetAwaiter()
        // .GetResult()' (bloqueante). Parallel.For reparte el trabajo en el ThreadPool, que NO
        // tiene 3 hilos libres listos al instante para trabajo bloqueante — los inyecta de a uno
        // cada ~500ms-1s bajo presión (política de crecimiento del pool, no de cómputo). Con
        // llamadas de 1-3+ minutos, el "paralelo" terminaba corriendo secuencial en la práctica
        // (bug real 2026-07-14: confirmado en el log, cero solapamiento entre requests pese a
        // MaxDegreeOfParallelism=3). Fix: TaskCreationOptions.LongRunning crea un hilo DEDICADO
        // por tarea, por fuera del ThreadPool — sin depender de su ritmo de inyección.
        private string[] RunChunksParallel(string vista, string kbName, Section s, int sectionIndex,
            List<JArray> chunks, JObject extras, string baseSpec, bool useContinuation,
            int[] stepDoneBox, int totalSteps, string stepWordSingular)
        {
            var results = new string[chunks.Count];
            var stepLock = new object();
            using (var throttle = new System.Threading.SemaphoreSlim(ParallelDegree))
            {
                var tasks = new System.Threading.Tasks.Task[chunks.Count];
                for (int c = 0; c < chunks.Count; c++)
                {
                    int idx = c;
                    throttle.Wait();
                    tasks[idx] = System.Threading.Tasks.Task.Factory.StartNew(() =>
                    {
                        try
                        {
                            var dataJson = BuildChunkJson(s.ItemsKey, chunks[idx], extras);
                            var spec = useContinuation && idx > 0 ? baseSpec + ContinuationSuffix : baseSpec;
                            var md = RunSection(vista, kbName, s, sectionIndex, idx, spec, dataJson);
                            results[idx] = md;

                            lock (stepLock)
                            {
                                stepDoneBox[0]++;
                                var stepLabel = chunks.Count > 1
                                    ? $"{s.Title} ({stepWordSingular} {idx + 1}/{chunks.Count})"
                                    : s.Title;
                                _thinking(stepDoneBox[0], totalSteps, $"Reporte {vista} — {stepLabel}");
                                Log.Info($"[Docs] {vista} paso {stepDoneBox[0]}/{totalSteps}: {stepLabel} ({chunks[idx].Count} ítems)");
                            }
                        }
                        finally { throttle.Release(); }
                    }, System.Threading.Tasks.TaskCreationOptions.LongRunning);
                }
                System.Threading.Tasks.Task.WaitAll(tasks);
            }
            return results;
        }

        // Parte una lista en bloques acotados por tamaño serializado (no por cantidad de
        // ítems): un ítem individual enorme queda solo en su propio bloque en vez de cortarse
        // a la mitad o descartarse. Con lista vacía devuelve UN bloque vacío (para que la
        // sección igual se redacte con su "no hay X").
        private static List<JArray> ChunkBySize(JArray items, int maxChars)
        {
            var chunks = new List<JArray>();
            if (items == null || items.Count == 0)
            {
                chunks.Add(new JArray());
                return chunks;
            }

            var current = new JArray();
            int currentLen = 0;
            foreach (var item in items)
            {
                var itemLen = item.ToString(Formatting.None).Length;
                if (current.Count > 0 && currentLen + itemLen > maxChars)
                {
                    chunks.Add(current);
                    current = new JArray();
                    currentLen = 0;
                }
                current.Add(item);
                currentLen += itemLen;
            }
            if (current.Count > 0) chunks.Add(current);
            return chunks;
        }

        private static string BuildChunkJson(string itemsKey, JArray items, JObject extras)
        {
            var root = extras != null ? (JObject)extras.DeepClone() : new JObject();
            root[itemsKey ?? "objetos"] = items;
            return root.ToString(Formatting.None);
        }

        private string RunSection(string vista, string kbName, Section s, int index,
            int chunkIndex, string spec, string dataJson)
        {
            var prompt =
                "Sos un redactor de documentación de software. Escribí SOLO el markdown de las " +
                "secciones pedidas para el reporte " + vista + " de la Knowledge Base GeneXus \"" +
                kbName + "\". Tono formal, profesional y neutro (sin chistes ni exclamaciones). " +
                "Prosa concisa; el peso lo llevan tablas y diagramas. No inventar NADA que no " +
                "esté en DATOS. No agregar introducciones ni cierres fuera de las secciones. " +
                LanguageDirective(_language) + " " +
                D2Rules + " " + WritingRules +
                (vista == "funcional" ? FuncionalSecurityExclusionRule : "") + "\n\n" +
                "SECCIONES A ESCRIBIR: " + spec.Replace("{kb}", kbName) + "\n\n" +
                "DATOS (única fuente de verdad):\n" + dataJson;

            var opts = new LlmRunOptions
            {
                // Sesión aislada por bloque: una respuesta atrasada jamás contamina el chat, y
                // el historial de cada sesión no crece sin límite aunque haya miles de bloques.
                SessionId = _chatSessionId + "::docs-" + vista + "-" + index + "-" + chunkIndex,
                AgentType = null,
                Model     = _model
            };

            // UN solo intento acá: OpenCodeHttpClient.PostJsonAsync ya reintenta 3 veces con
            // backoff (300s + 90s + 90s = 480s) antes de tirar la excepción. Repetir todo el
            // ciclo una segunda vez acá arriba (como hacía antes con attempt<=2) DUPLICABA el
            // peor caso a 16 minutos por bloque sin agregar resiliencia real — si el proveedor
            // estuvo colgado 8 minutos derecho, repetir el mismo ciclo completo no ayuda (bug
            // real 2026-07-14, confirmado en el log: 16 min/bloque en KB HubContable2).
            try
            {
                // Reaplicado en cada llamada (no solo una vez al iniciar el pipeline): una
                // sección puede correr varios minutos después del inicio, y un mensaje de
                // chat concurrente puede haber pisado el timeout del cliente compartido
                // mientras tanto.
                _applyTimeout(_timeoutSeconds);
                var resp = _llm.Run(opts, prompt);
                var text = resp?.Explanation;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    var cleaned = CleanMarkdown(text);
                    // Bug real 2026-07-16: s.IsFlowSection se definía y se marcaba true en las
                    // secciones de flujo, pero nada insertaba el marcador '<!--d2:flow-->' que
                    // D2Renderer/D2FlowAnimator buscan para animar — la bandera nunca se leía en
                    // ningún lado, así que la animación de flujo jamás se activaba pese a estar
                    // implementada. Se inserta acá, justo antes de cada fence '```d2'.
                    if (s.IsFlowSection && _animate) cleaned = FlowMarkerRx.Replace(cleaned, "<!--d2:flow-->\n```d2");
                    return cleaned;
                }
                Log.Warn($"[Docs] Sección '{s.Title}' bloque {chunkIndex + 1}: respuesta vacía.");
            }
            catch (Exception ex)
            {
                Log.Error($"[Docs] Sección '{s.Title}' bloque {chunkIndex + 1} falló.", ex);
            }
            return null;
        }

        // El modelo a veces envuelve la respuesta en ```markdown ... ``` — sacarlo.
        // Líneas de charla del modelo que a veces se cuelan en vez de (o además de) el markdown
        // pedido — ej: "I'll generate the technical documentation... Would you authorize
        // proceeding?" quedó grabado tal cual en un reporte real (bug 2026-07-14, KB
        // HubContable2). No es markdown de ninguna sección: se descarta la línea entera.
        private static readonly System.Text.RegularExpressions.Regex ConversationalLeakRx =
            new System.Text.RegularExpressions.Regex(
                @"^(I'll |I will |Let me |Sure[,.]|Voy a generar|Aquí (tienes|está|va)|" +
                @"¿(Confirmás|Autorizás|Continúo|Procedo|Querés que)|" +
                @"Would you (like|authorize)|Should I proceed|Let me know).*$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                System.Text.RegularExpressions.RegexOptions.Multiline);

        // Marca cada fence ```d2 de una sección IsFlowSection con el comentario que
        // D2Renderer/D2FlowAnimator buscan para animar (ver RunSection).
        private static readonly System.Text.RegularExpressions.Regex FlowMarkerRx =
            new System.Text.RegularExpressions.Regex(@"```d2\b");

        private static string CleanMarkdown(string text)
        {
            var t = text.Trim();
            if (t.StartsWith("```"))
            {
                var firstNewline = t.IndexOf('\n');
                if (firstNewline > 0 && t.EndsWith("```"))
                    t = t.Substring(firstNewline + 1, t.Length - firstNewline - 4).Trim();
            }
            // El saneo/validación real de los diagramas D2 vive en D2RepairService (Nexus.Tools),
            // que corre sobre el .md completo al final del pipeline (ver SaveKbDocumentationTool)
            // — acá solo se limpia texto de charla que a veces se cuela en la respuesta.
            return ConversationalLeakRx.Replace(t, "").Trim();
        }

        // ── Datos ───────────────────────────────────────────────────────────

        private JObject _payloadCache;

        private JObject GetPayload()
        {
            if (_payloadCache != null) return _payloadCache;   // una extracción para ambas vistas
            try
            {
                var result = new GenerateKbDocumentationTool().Execute(_session,
                    new Dictionary<string, object>
                    {
                        ["scope"] = "full_kb",
                        ["maxObjects"] = int.MaxValue
                    });
                if (result == null || !result.Success || result.Data == null) return null;
                _payloadCache = JObject.FromObject(result.Data);
                return _payloadCache;
            }
            catch (Exception ex)
            {
                Log.Error("[Docs] GetPayload falló.", ex);
                return null;
            }
        }

        private static JArray UserObjects(JObject jo) =>
            jo["userObjects"] as JArray ?? new JArray();

        /// <summary>
        /// Agrupa userObjects por MÓDULO (no por objeto individual) — acotado por cantidad de
        /// módulos de la KB, que es chica y estable (decenas, no miles), a diferencia de la
        /// cantidad de objetos (que sí puede ser enorme). Se usa para las secciones de síntesis
        /// global (Resumen ejecutivo, Ficha técnica): necesitan ver la solución COMPLETA de una
        /// mirada sin que el prompt crezca con la cantidad de objetos de la KB.
        /// </summary>
        // Agrupa por (módulo, tipo) y no solo por módulo: si TODA la KB vive en un único módulo
        // (o cae en "(sin módulo)"), agrupar solo por módulo daría UN grupo gigante representado
        // por apenas 5 descripciones de muestra — un resumen ejecutivo pobre y no representativo
        // de millones de objetos, aunque el prompt no reviente por tamaño. GeneXus tiene un
        // puñado fijo de tipos de objeto (~50: Transaction, Procedure, WebPanel...), así que
        // partir también por tipo da grupos más chicos y representativos sin volver a depender
        // de la cantidad de objetos (sigue acotado por módulos × tipos, nunca por objetos).
        private static JArray ModuleGroups(JObject jo) =>
            new JArray(UserObjects(jo)
                .GroupBy(o => ((string)o["module"] ?? "(sin módulo)", (string)o["type"] ?? "(sin tipo)"))
                .Select(g => new JObject
                {
                    ["module"] = g.Key.Item1,
                    ["type"] = g.Key.Item2,
                    ["objectCount"] = g.Count(),
                    ["sampleDescriptions"] = new JArray(g.Select(o => (string)o["description"])
                        .Where(d => !string.IsNullOrWhiteSpace(d)).Distinct().Take(5))
                }));

        /// <summary>
        /// Recorta cada objeto a los campos que la sección necesita (sin trocear todavía).
        /// excludedObjectNames != null → sección de NEGOCIO del funcional: filtra ANTES de
        /// recortar campos (necesita "module", que varias secciones ni siquiera piden entre sus
        /// `fields`) vía IsAlwaysExcludedFromFuncional. null → sección técnica, sin filtrar.
        /// </summary>
        private static JArray SlimObjects(JObject jo, string[] fields, HashSet<string> excludedObjectNames = null)
        {
            var objs = UserObjects(jo).Cast<JObject>().AsEnumerable();
            if (excludedObjectNames != null)
                objs = objs.Where(o => !IsAlwaysExcludedFromFuncional(o, excludedObjectNames));
            return new JArray(objs.Select(o =>
            {
                var slim = new JObject();
                foreach (var f in fields)
                {
                    var v = o[f];
                    if (v != null && v.Type != JTokenType.Null) slim[f] = v;
                }
                return slim;
            }));
        }

        // GAM (GeneXus Access Manager) es infraestructura de seguridad, no negocio — el reporte
        // FUNCIONAL no debe detallar su lógica interna (no es lo que el usuario de negocio necesita
        // entender), a lo sumo mencionar que existe un paso de autenticación cuando otro objeto de
        // negocio real lo referencia. En KBs donde el cliente escribió sus propios wrappers de GAM
        // directamente en el Root Module (ej. GAMExampleLogin, GAM_BuildAppURL), el filtro por
        // módulo (userObjects vs frameworkUsed) no los separa — quedan mezclados con objetos de
        // negocio reales y generan diagramas de secuencia/reglas tan detallados como cualquier
        // Transaction real (bug reportado 2026-07-14, KB HubContable2: sección 'Flujos de trabajo'
        // con el detalle interno completo de GAMRoleSelect, GAMApplicationEntry, etc.). Se filtran
        // por NOMBRE (contiene 'GAM' en cualquier posición) solo en las secciones de NEGOCIO del
        // reporte funcional — el reporte técnico sigue viendo todo, ahí sí importa el detalle de
        // seguridad. Si la KB no usa GAM, este filtro no encuentra nada que sacar.
        private static bool IsGamRelated(string name) =>
            !string.IsNullOrEmpty(name) && name.IndexOf("GAM", StringComparison.OrdinalIgnoreCase) >= 0;

        // Regla ampliada del mismo día (pedido explícito 2026-07-14, KB HubContable2): además de
        // GAM, el reporte funcional excluye SIEMPRE cualquier objeto del módulo "Control" y
        // cualquier objeto cuyo nombre contenga "Logs_Save" o "Logs_Session" (logging técnico,
        // no negocio) — más la lista que el usuario tipeó en Ajustes ⚙ (match exacto de nombre,
        // no substring, a diferencia de GAM/Logs).
        private static bool IsAlwaysExcludedFromFuncional(JObject o, HashSet<string> customExcludedNames)
        {
            if (o == null) return false;
            var name = (string)o["name"];
            var module = (string)o["module"];

            if (IsGamRelated(name)) return true;
            if (!string.IsNullOrEmpty(module) &&
                string.Equals(module.Trim(), "Control", StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(name) &&
                (name.IndexOf("Logs_Save", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 name.IndexOf("Logs_Session", StringComparison.OrdinalIgnoreCase) >= 0)) return true;
            if (!string.IsNullOrEmpty(name) && customExcludedNames != null &&
                customExcludedNames.Contains(name)) return true;

            return false;
        }

        // Filtro profundo para el TÉCNICO cuando el usuario destildó 'Seguridad y despliegue
        // (GAM)' en el picker: a diferencia de ExcludeGam (que solo opera sobre una lista plana
        // de objetos "name"), acá GAM puede aparecer en cualquier nivel — un string suelto
        // (metrics.orphans, sinDescription son List<string>) o un objeto con campo "name"
        // (mostReferenced, mostDependencies, recentActivity, complexitySummary). Sin este filtro
        // profundo, destildar la sección de seguridad solo la omitía a ELLA, pero GAM seguía
        // apareciendo en Arquitectura/dependencias, Calidad del modelo y Actividad reciente (bug
        // reportado 2026-07-14, KB HubContable2). Recorre arrays y objetos recursivamente.
        private static JToken StripGam(JToken token)
        {
            if (token is JArray arr)
            {
                var kept = new JArray();
                foreach (var item in arr)
                {
                    if (item.Type == JTokenType.String && IsGamRelated((string)item)) continue;
                    if (item is JObject asObj && IsGamRelated((string)asObj["name"])) continue;
                    kept.Add(StripGam(item));
                }
                return kept;
            }
            if (token is JObject obj)
            {
                var result = new JObject();
                foreach (var prop in obj.Properties())
                    result[prop.Name] = StripGam(prop.Value);
                return result;
            }
            return token;
        }

        /// <summary>Campos de resumen (chicos, no crecen con la cantidad de objetos de la KB).</summary>
        private static JObject SummaryExtras(JObject jo, string[] extraTopLevel = null)
        {
            var root = new JObject
            {
                ["totalObjects"]      = jo["totalObjects"],
                ["excludedInstalled"] = jo["excludedInstalled"],
                ["frameworkUsed"]     = new JArray(
                    (jo["frameworkUsed"] as JArray ?? new JArray())
                    .Select(f => (string)f["name"]).Where(n => n != null))
            };
            if (extraTopLevel != null)
                foreach (var key in extraTopLevel)
                    if (jo[key] != null) root[key] = jo[key];
            return root;
        }

        private void SaveChunk(string vista, string markdown, bool createNew, bool isFinal, int totalSteps)
        {
            try
            {
                // Pedido explícito 2026-07-16: más detalle en el TEXTO que acompaña la barra de
                // progreso (no tocar la barra en sí) durante el paso final (isFinal=true), que es
                // donde corre la reparación de diagramas D2 — antes esa etapa no mostraba nada,
                // el usuario solo veía el último "paso N/N" quieto durante mucho rato sin saber
                // qué estaba pasando. La barra queda clavada en N/N (ya es el último paso real);
                // solo cambia el texto.
                Action<string> onProgress = msg => _thinking(totalSteps, totalSteps, $"Reporte {vista} — {msg}");
                var result = new SaveKbDocumentationTool(_llm, _model, _sketch, _shadow, _runFolder, onProgress)
                    .Execute(_session,
                    new Dictionary<string, object>
                    {
                        ["reportType"] = vista == "funcional" ? "funcional" : "tecnico",
                        ["markdown"]   = markdown,
                        ["mode"]       = createNew ? "create" : "append",
                        ["isFinal"]    = isFinal
                    });
                if (result == null || !result.Success)
                    Log.Warn($"[Docs] SaveChunk {vista} (final={isFinal}) falló: {result?.Error}");
            }
            catch (Exception ex)
            {
                Log.Error($"[Docs] SaveChunk {vista} falló.", ex);
            }
        }
    }
}
