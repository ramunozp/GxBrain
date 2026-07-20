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
    public sealed partial class DocumentationPipeline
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
            return "IDIOMA: escribe TODO el reporte (títulos, texto, contenido de tablas, etiquetas/actores de diagramas) EN ESPAÑOL. Mantén los nombres de objetos/atributos/módulos GeneXus tal cual están en la KB — nunca traduzcas esos nombres.";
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
            "(d) RESPUESTA: escribe ÚNICAMENTE el markdown de las secciones pedidas — JAMÁS " +
            "preguntas de confirmación ('¿autorizas que...?', '¿continúo?', 'Would you like me " +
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
            "Con los datos de este bloque (grupos de módulo+tipo de objeto), escribe 2-4 líneas " +
            "EN TEXTO PLANO (sin títulos, sin encabezados markdown, sin diagramas) resumiendo " +
            "objetivamente qué hace cada grupo de este bloque según sus descripciones reales. Es " +
            "un insumo interno para redactar el reporte final después — NO es el reporte en sí.";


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
                "Eres un redactor de documentación de software. Escribe SOLO el markdown de las " +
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
                Model     = _model,
                Purpose   = "docs",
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

    }
}
