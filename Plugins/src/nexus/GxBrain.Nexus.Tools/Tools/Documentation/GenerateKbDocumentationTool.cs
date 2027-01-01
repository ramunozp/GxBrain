using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Artech.Architecture.Common.Descriptors;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using Artech.Udm.Framework;
using Artech.Udm.Framework.References;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Design;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Extrae metadata estructurada (parts, relaciones, índice) de uno o todos los objetos
    /// de la KB, para que el LLM la sintetice en el reporte doble-vista (funcional + técnica).
    /// La tool NO redacta el markdown ni renderiza D2 — solo entrega datos verificados
    /// del SDK, evitando que el LLM invente contenido (ver feedback_no_soluciones_sin_verificar).
    /// </summary>
    public class GenerateKbDocumentationTool : KbToolBase
    {
        private const int DefaultMaxObjects = 60;

        public override string Name => "generate_kb_documentation";

        public override string Description =>
            "IMPORTANTE: para generar el REPORTE COMPLETO de la KB (funcional y/o técnico) usar " +
            "la tool generate_kb_report — corre el pipeline automático del plugin, NO requiere " +
            "aprobación ni plan de fases, y produce .md + visor HTML + SVGs. Esta tool " +
            "(generate_kb_documentation) es solo para EXTRAER metadata estructurada de un objeto " +
            "GeneXus o de toda la KB (parts, reglas, eventos, variables, relaciones de tabla) " +
            "cuando se necesita consultarla o documentar algo puntual. scope=single_object devuelve el " +
            "detalle completo de un objeto; scope=full_kb devuelve SOLO la solución del usuario: " +
            "userObjects (objetos del Root Module, lo que el usuario construyó) + frameworkUsed " +
            "(objetos de módulos instalados referenciados por la solución, con usedBy). Los módulos " +
            "instalados sin uso vienen resumidos en excludedInstalled y NO deben documentarse como " +
            "funcionalidad — a lo sumo una línea. REGLAS DE REDACCIÓN: (1) documentar como " +
            "funcionalidad únicamente userObjects; (2) frameworkUsed se menciona solo como " +
            "infraestructura de apoyo, indicando qué objeto del usuario lo usa; (3) restServices " +
            "lista los servicios REST expuestos según la especificación OpenAPI/Swagger real del " +
            "environment — si viene vacío, decir que no hay servicios REST expuestos; (4) DIAGRAMAS " +
            "OBLIGATORIOS en bloques ```d2``` (lenguaje D2/d2lang — NUNCA Mermaid, ver D2Rules): " +
            "para el modelo de datos usar el campo dataModelDiagram (ver más abajo, YA VIENE " +
            "ARMADO); si dataModel viene vacío, decir que la KB no tiene tablas; " +
            "EL DIAGRAMA DE DEPENDENCIAS, EL DE CLASES Y EL DE MODELO DE DATOS YA VIENEN " +
            "ARMADOS: en la vista técnica, los campos dependencyDiagram, classDiagram y " +
            "dataModelDiagram del payload traen el D2 " +
            "completo y correcto (calculado en código desde el SDK, con capas UI/lógica/datos/" +
            "vistas/externos ya asignadas por tipo real de objeto y los ciclos de llamada ya " +
            "resaltados en rojo) — PEGAR ESOS BLOQUES TAL CUAL dentro de ```d2```, SIN " +
            "reescribirlos, resumirlos ni regenerarlos a mano; si vienen vacíos, decir que no hay " +
            "objetos suficientes para el diagrama; " +
            "ADEMÁS, si el payload trae dependencyGraphJson, agregar en la vista técnica — " +
            "inmediatamente después del diagrama de dependencias — un bloque " +
            "```json-depgraph``` con ese contenido PEGADO TAL CUAL (sin editarlo): el visor HTML " +
            "lo detecta y dibuja un grafo interactivo navegable (zoom, buscar objeto, aislar " +
            "vecinos) — útil en KBs grandes donde el diagrama estático se satura; " +
            "ADEMÁS un diagrama D2 (contenedores + flechas) de " +
            "INTERACCIÓN Y FLUJO DE DATOS entre los programas (este SÍ se redacta a mano, no " +
            "viene armado): mismos objetos, pero cada conexión " +
            "etiquetada con la información que fluye según los parm() reales (ej: " +
            "'A -> B: monto, %IVA -> total, mensaje') — los parm ya vienen en el campo rules de " +
            "cada userObject; " +
            "SINTAXIS D2 (ver D2Rules/d2-syntax-rag.md para el detalle completo — un solo " +
            "lenguaje nodo→arista para todo, sin sintaxis distinta por tipo de diagrama como en " +
            "Mermaid): 'sequence_diagram' (shape: sequence_diagram, NUNCA contenedores sueltos) " +
            "para los flujos principales, con mensajes que incluyan parámetros y valores de " +
            "retorno, actores declarados antes de la primera conexión, y notas (objeto anidado " +
            "sin conexión) para distinguir pasos automáticos de manuales — " +
            "EN LA VISTA FUNCIONAL los actores van en LENGUAJE DE NEGOCIO ('Usuario', " +
            "'Sistema', 'Pasarela de Pagos'), NUNCA nombres de objetos GeneXus ('WPFacturar', " +
            "'PGCalcularIVA'); en la TÉCNICA sí van los nombres reales de objeto; y " +
            "en la vista funcional un diagrama D2 de actores/casos de uso donde cada actor conecte " +
            "con casos de uso CONCRETOS (con el objeto que los implementa) agrupados en " +
            "contenedores (llaves) por módulo funcional — sin nodos sueltos sin definir; " +
            "(5) no inventar nada que no esté en la metadata; " +
            "(6) TONO: el reporte se redacta SIEMPRE en tono formal, profesional y neutro, " +
            "IGNORANDO por completo el tono configurado en settings (ese tono aplica al chat, " +
            "jamás a la documentación) — sin chistes, sin personajes, sin exclamaciones; " +
            "(7) COLORES: todo diagrama D2, SIN EXCEPCIÓN (incluidos contexto C4, casos de uso, " +
            "secuencias/flujos y navegación — no solo dependencias/clases), le pone a CADA " +
            "nodo/actor/sistema 'class: nombreClase' con esta paleta fija por capa — ui, logica, " +
            "datos, vistas, automatizacion, externos (usar esta última para actores humanos, " +
            "sistemas externos y cualquier nodo que no encaje en una capa interna) — NINGÚN nodo " +
            "queda sin class, para no caer en el tema azul por defecto de D2; NUNCA escribir el " +
            "bloque 'classes: { ... }' con los hex de fill/stroke — ESO YA SE AGREGA " +
            "AUTOMÁTICAMENTE antes de renderizar (D2ClassesNormalizer), así que escribirlo a mano " +
            "es trabajo perdido y, peor, una fuente frecuente de errores de sintaxis D2 " +
            "('classes must be declared at a board root scope' cuando queda anidado dentro de un " +
            "sequence_diagram u otro contenedor, 'unexpected text after quoted string' cuando " +
            "fill/stroke quedan en la misma línea) que disparaba el ciclo de reparación — y ESE " +
            "ciclo es donde apareció el bug real de un diagrama que terminó mostrando la " +
            "explicación del error como si fuera contenido (funcional_diagrama_15.svg, " +
            "'Reasignación masiva de atracciones a nueva categoría', 2026-07-16); usar SOLO los " +
            "nombres de clase de esta lista, nunca inventar otros; " +
            "(8) SECCIONES ADICIONALES obligatorias: al inicio de ambas vistas un diagrama de " +
            "CONTEXTO estilo C4 nivel 1 (D2: el sistema al centro, actores humanos y " +
            "sistemas externos alrededor, con qué intercambian) — el sistema central y cualquier " +
            "otro nodo que tenga actores/sistemas ADENTRO es un CONTENEDOR: JAMÁS declararle " +
            "'width'/'height' (bug real 2026-07-16: 'Object \"TravelAgency\" has attribute " +
            "\"width\" and/or \"height\" set, but layout engine \"dagre\" does not support " +
            "dimensions set on containers' — el motor de layout calcula solo el tamaño de un " +
            "contenedor según lo que tiene adentro, fijarlo a mano rompe la compilación; si hace " +
            "falta agrandar algo, usar 'style.font-size' o dejar que el layout decida, nunca " +
            "'width'/'height' en un nodo con hijos); en la funcional un GLOSARIO de " +
            "términos del dominio; en la funcional TAMBIÉN una MATRIZ DE TRAZABILIDAD (tabla: " +
            "objetivo de negocio → módulo funcional → caso de uso que lo implementa), construida " +
            "con el campo module y las descriptions de userObjects, para verificar que no se " +
            "construyó nada sin propósito de negocio; en la técnica una sección CALIDAD DEL " +
            "MODELO con datos de la " +
            "metadata: objetos sin description, objetos huérfanos (sin referencias entrantes ni " +
            "salientes según userObjects), CICLOS DE LLAMADA (metrics.cycles: grupos de objetos " +
            "que se llaman entre sí directa o indirectamente — ya vienen resaltados en rojo en " +
            "dependencyDiagram, listar cada grupo con los nombres reales) y COMPLEJIDAD/TAMAÑO " +
            "(complexity de cada userObject: líneas de código y puntos de decisión — If/For/Case/" +
            "While/Do Case — ya contados en código; listar en tabla los 10 objetos con más " +
            "puntos de decisión como candidatos a refactor); en la técnica, si el payload trae " +
            "detectedPatterns, una línea en la Ficha Técnica listando los patrones/frameworks " +
            "reconocidos (K2BTools, WorkWithPlus, etc.) porque impactan el mantenimiento; " +
            "(9) AUDIENCIA — cada vista sirve a un público distinto y NO se mezclan: la " +
            "FUNCIONAL es para negocio/gerencia/usuario final: objetivo de negocio, flujos de " +
            "trabajo paso a paso, casos de uso con condición de éxito, reglas de negocio; " +
            "PROHIBIDO en la funcional: código fuente, nombres de servidores/BD/infraestructura, " +
            "jerga técnica sin traducir (API, query, script, SDT); la TÉCNICA es para " +
            "desarrolladores/arquitectos/soporte: arquitectura y dependencias, modelo de datos " +
            "con diccionario de tablas, especificación de los servicios REST (endpoint, método, " +
            "parámetros), requisitos de entorno (versión GeneXus, generador, DBMS) y " +
            "seguridad/despliegue; PROHIBIDO en la técnica: narrativa comercial, manual de " +
            "usuario ('presione el botón...'), opiniones subjetivas; " +
            "(10) ESTRUCTURA fija de secciones — FUNCIONAL: 1 Resumen ejecutivo y objetivo de " +
            "negocio, 2 Alcance y contexto (diagrama C4 + matriz de trazabilidad), 3 Actores y " +
            "roles (diagrama casos de uso), 4 Módulos funcionales, 5 Flujos de trabajo " +
            "(secuencias en lenguaje de negocio), 6 Casos de uso (tabla: actor, objetivo, pasos, " +
            "condición de éxito — y para cada uno su HISTORIA DE USUARIO en formato Given-When-" +
            "Then, redactada a partir de las mismas reglas/eventos, útil para armar pruebas), " +
            "7 Reglas de negocio (incluir ahí, si el payload trae userMessages, los mensajes que " +
            "ve el usuario ante error — 'Conexión perdida', 'Fondos insuficientes' — asociados a " +
            "su caso de uso), 8 Glosario; en Wireframes agregar además el MAPA DE NAVEGACIÓN " +
            "entre pantallas (campo navigationDiagram del payload, pegarlo tal cual, mismo trato " +
            "que dependencyDiagram/classDiagram/dataModelDiagram — no redactarlo a mano); " +
            "TÉCNICA: 1 Ficha técnica " +
            "(KB, versión GeneXus, generador, DBMS, entorno, patrones/frameworks detectados), " +
            "2 Contexto técnico (C4), 3 Arquitectura y dependencias (+ diagrama de " +
            "interacción/flujo de datos + navigationDiagram si aplica), 4 Modelo de datos (MER + " +
            "diccionario de tablas), " +
            "5 Especificación de servicios REST, 6 Diccionario de componentes (objeto, tipo, " +
            "parámetros, propósito — mencionar por objeto si usesSession indica uso de sesión/" +
            "ClientStorage), 7 Seguridad y despliegue (si el payload trae configKeys, listar los " +
            "NOMBRES de claves de configuración externalizadas en Web.config — JAMÁS sus " +
            "valores, mostrar un valor real sería una fuga de credenciales), 8 Calidad del " +
            "modelo, 9 Infraestructura instalada (resumen); " +
            "(11) EFICIENCIA — la respuesta de full_kb ya trae TODO lo necesario (references, " +
            "source, rules con parm, events y formLayout de cada userObject, dataModel, " +
            "restServices con parámetros y respuestas, metrics con fan-in/fan-out/huérfanos, " +
            "recentActivity): PROHIBIDO recorrer la KB con list_objects_by_type, " +
            "get_source_part, get_rules_part, get_object_context o search_kb_objects para " +
            "redactar el reporte, y PROHIBIDO llamar full_kb más de una vez (la respuesta se " +
            "cachea 10 min — reutilízala); única excepción: si un campo termina en '[truncado]' " +
            "y ese contenido es imprescindible, pedirlo puntual con scope=single_object o " +
            "get_form_layout; " +
            "(11b) en la FUNCIONAL, con el formLayout de cada pantalla dibujar un WIREFRAME " +
            "simple (bloques de la pantalla en un diagrama D2 o tabla) — cubre la sección " +
            "de mockups; en la TÉCNICA usar metrics para Calidad del Modelo (tabla de más " +
            "referenciados, más dependencias, huérfanos) y recentActivity para una tabla de " +
            "actividad reciente; " +
            "(12) NO usar propose_phases/confirm_phases para documentación — el reporte completo " +
            "va SIEMPRE por generate_kb_report (automático, sin aprobación); si por pedido " +
            "explícito del usuario se redacta a mano, usar el parámetro view de esta tool por " +
            "vista para achicar el payload; " +
            "(13) KBs GRANDES sin recortar contenido — hay un tiempo máximo por fase, así que " +
            "redactar DIRECTO el markdown final (sin borradores) con prosa concisa (diagramas y " +
            "tablas cargan el peso), y si el reporte es largo NO recortarlo: dividir su " +
            "redacción en SUB-FASES por grupos de secciones y guardarlas incrementalmente con " +
            "save_kb_documentation — la primera parte con mode=create + isFinal=false, las " +
            "siguientes con mode=append + isFinal=false, y la última con mode=append + " +
            "isFinal=true (solo ahí se generan el visor HTML y los SVG). Cada sub-fase debe " +
            "guardar lo suyo ANTES de terminar. CADA NÚMERO DE SECCIÓN/SUBSECCIÓN SE ESCRIBE UNA " +
            "SOLA VEZ EN TODO EL REPORTE (bug real 2026-07-16, KB TravelAgency_GX16Course: '## 8. " +
            "Reglas de negocio'/'### 8.1'/'## 9. Glosario' aparecieron repetidos 6 veces porque " +
            "cada sub-fase, al no terminar de cubrir un grupo grande de objetos en una sola " +
            "pasada, volvía a escribir el título de la sección/subsección para la parte " +
            "siguiente): si una sección no entra en una sola sub-fase, la sub-fase SIGUIENTE " +
            "continúa el contenido DIRECTO, sin repetir '## N. Título' ni '### N.M Título' — como " +
            "mucho un separador liviano en negrita, nunca un heading markdown con el mismo número " +
            "('**(continuación)**', sin '##'/'###' y sin volver a poner el número de sección); " +
            "antes de escribir cualquier heading numerado, releer qué llevas escrito hasta ahora " +
            "en esta conversación y confirmar que ese número todavía no se usó. " +
            "Vista funcional y vista técnica son reportes .md SEPARADOS (cada una con su " +
            "reportType: funcional o tecnico); " +
            "(14) COHERENCIA — antes de dar el reporte por terminado, releer cada afirmación " +
            "(texto, tablas Y diagramas redactados a mano) y verificar que sea consistente con " +
            "la metadata real del payload y consigo misma — NO alcanza con que el D2 compile o " +
            "que el texto suene razonable: (a) en cada conexión de un diagrama redactado a mano " +
            "(contexto C4, casos de uso, secuencias — los diagramas con 'YA VIENE ARMADO' no " +
            "aplica, esos son correctos por construcción), el SENTIDO de la flecha debe coincidir " +
            "con el significado de su propia etiqueta (bug real 2026-07-16: una conexión rotulada " +
            "'Resultados de consultas' — que conceptualmente fluye de la base de datos hacia el " +
            "sistema — apuntaba al revés, hacia SQL Server); (b) un objeto/tabla/módulo mencionado " +
            "en el texto debe existir en userObjects/dataModel/frameworkUsed con ese nombre exacto, " +
            "nunca uno inventado o aproximado; (c) los números y conteos (cantidad de módulos, " +
            "objetos, tablas, servicios) deben surgir de contar el payload, no estimarse; (d) una " +
            "regla de negocio descrita en prosa debe poder rastrearse hasta la rule/evento real " +
            "de algún userObject citado — si no hay dato de respaldo, no se afirma.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("scope", "string", "Alcance de la documentación",
                new List<string> { "single_object", "full_kb" }),
            Optional("objectName", "string",
                "Nombre exacto del objeto. Requerido si scope=single_object."),
            Optional("objectType", "string",
                "Tipo del objeto (si se omite y scope=single_object, se auto-detecta)."),
            Optional("maxObjects", "integer",
                "Máximo de objetos a incluir en el índice cuando scope=full_kb", DefaultMaxObjects),
            Optional("view", "string",
                "Con scope=full_kb: 'funcional' devuelve solo lo que la vista funcional necesita " +
                "(descriptions, references, events, formLayout, rules); 'tecnica' solo lo técnico " +
                "(references, rules/parm, source, dataModel, restServices, metrics, recentActivity). " +
                "Usar SIEMPRE la vista de la fase en curso — el payload es la mitad y el reporte " +
                "sale mucho más rápido. Omitir solo si se necesita todo junto.")
        );

        // Sin restricción de tipo: aplica a toda la KB o a cualquier objeto individual.
        public override IReadOnlyList<string> ApplicableTypes => null;
        public override string RequiredPart => null;

        // Solo lectura: no modifica la KB, no requiere aprobación de diff.
        public override bool IsReadOnly => true;
        public override bool RequiresDiffApproval => false;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string scope = GetString(parameters, "scope");

            if (!string.Equals(scope, "single_object", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(scope, "full_kb", StringComparison.OrdinalIgnoreCase))
            {
                return ToolResult.Fail("scope inválido. Valores permitidos: single_object, full_kb.");
            }

            var model = GetCurrentModel();
            if (model == null)
                return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            try
            {
                return string.Equals(scope, "single_object", StringComparison.OrdinalIgnoreCase)
                    ? ExecuteSingleObject(session, model, parameters)
                    : ExecuteFullKb(session, model, parameters);
            }
            catch (Exception ex)
            {
                Log.Error($"Error en generate_kb_documentation (scope='{scope}').", ex);
                throw;
            }
        }

        // ── scope=single_object ────────────────────────────────────────────

        private ToolResult ExecuteSingleObject(SessionContext session, KBModel model,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");

            if (string.IsNullOrWhiteSpace(name))
                return ToolResult.Fail("objectName es requerido cuando scope=single_object.");

            Log.Info($"[Sesión {session.SessionId}] Documentando objeto '{name}' tipo='{type}'.");

            var obj = FindObject(model, name, type);
            if (obj == null)
            {
                var typeHint = string.IsNullOrWhiteSpace(type) ? string.Empty : $" ({type})";
                return ToolResult.Fail($"Objeto '{name}'{typeHint} no encontrado en la KB.");
            }

            type = obj.TypeDescriptor?.Name ?? obj.Type.ToString();
            var availableParts = KbObjectPartRegistry.GetParts(type);

            string source = availableParts.Contains(GxPart.Source)
                ? GetSourcePartTool.GetSourceCode(obj)
                : null;

            string rules = availableParts.Contains(GxPart.Rules)
                ? obj.Parts.Get<RulesPart>()?.Source
                : null;

            string events = availableParts.Contains(GxPart.Events)
                ? obj.Parts.Get<EventsPart>()?.Source
                : null;

            List<object> variables = null;
            if (availableParts.Contains(GxPart.Variables))
            {
                var vp = obj.Parts.Get<VariablesPart>();
                variables = vp?.Variables.Select(v => (object)new
                {
                    name             = v.Name,
                    dataType         = v.Type.ToString(),
                    length           = v.Length,
                    basedOnAttribute = v.AttributeBasedOn?.Name
                }).ToList() ?? new List<object>();
            }

            List<object> attributes = null;
            if (availableParts.Contains(GxPart.Table) && obj is Artech.Genexus.Common.Objects.Transaction trn)
            {
                attributes = new List<object>();
                var level = trn.Structure.GetLevels().FirstOrDefault();
                if (level != null)
                {
                    foreach (TransactionAttribute ta in level.Attributes)
                    {
                        attributes.Add(new
                        {
                            name         = ta.Attribute.Name,
                            dataType     = ta.Attribute.Type.ToString(),
                            isPrimaryKey = ta.IsKey,
                            isForeignKey = ta.IsForeignKey
                        });
                    }
                }
            }

            return ToolResult.Ok(new
            {
                objectName    = obj.Name,
                objectType    = type,
                description   = obj.Description,
                module        = obj.Module?.Name,
                availableParts,
                source,
                rules,
                events,
                variables,
                attributes
            });
        }

        // ── scope=full_kb ──────────────────────────────────────────────────

        // Caché de la última corrida full_kb: el LLM suele pedirla varias veces en una misma
        // generación de reportes (funcional + técnico, o tras un reintento del orquestador) y
        // cada corrida recorre toda la KB (~50s en KBs grandes). TTL corto para no servir
        // datos viejos tras un cambio en la KB.
        // Un slot por cacheKey (no un único slot global): con dos KBs abiertas en el mismo
        // proceso, un lock global las serializaba entre sí aunque tuvieran cacheKey distinto.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, object Payload)> _cacheByKey
            = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime, object)>();
        private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);

        private ToolResult ExecuteFullKb(SessionContext session, KBModel model,
            IReadOnlyDictionary<string, object> parameters)
        {
            int maxObjects = GetInt(parameters, "maxObjects", DefaultMaxObjects);
            if (maxObjects <= 0) maxObjects = DefaultMaxObjects;

            string view = (GetString(parameters, "view") ?? "").Trim().ToLowerInvariant();
            bool funcional = view == "funcional";
            bool tecnica   = view == "tecnica";

            string cacheKey = $"{session.KbPath}|{maxObjects}|{view}";
            if (_cacheByKey.TryGetValue(cacheKey, out var cached)
                && DateTime.UtcNow - cached.At < CacheTtl)
            {
                Log.Info($"[Sesión {session.SessionId}] full_kb servido desde caché.");
                return ToolResult.Ok(cached.Payload);
            }

            Log.Info($"[Sesión {session.SessionId}] Documentando KB completa (máx {maxObjects} objetos).");

            var all = model.Objects.GetAll().Where(o => !GxBrain.Core.Tools.InternalObjectNames.IsInternal(o.Name)).ToList();

            // La solución del usuario vive en el Root Module. Los módulos instalados
            // (GeneXus, Unanimo, etc.) solo entran al reporte si algún objeto del usuario
            // los referencia — el resto se resume en excludedInstalled, nunca se documenta
            // como funcionalidad propia (feedback de un reporte de prueba: presentaba los
            // ExternalObjects/SDTs de fábrica como capacidades de la solución).
            var rootModule = Artech.Architecture.Common.Objects.Module.GetRoot(model);

            bool IsUserSpace(KBObject o) =>
                o.Module == null || (rootModule != null && o.Module.Key.Equals(rootModule.Key));

            var userObjects = all.Where(IsUserSpace).ToList();

            // Referencias salientes de la solución: grafo completo entre objetos del usuario
            // (para el diagrama de dependencias y el análisis de huérfanos) + 1 nivel hacia
            // módulos instalados (lo que el usuario USA). No se expande dentro del framework
            // para no arrastrar el grafo completo de Unanimo/GeneXus.
            var frameworkUsed = new Dictionary<EntityKey, (KBObject Obj, string UsedBy)>();
            var userRefs = new Dictionary<EntityKey, List<string>>();
            foreach (var userObj in userObjects)
            {
                var refs = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (EntityReference refEntry in userObj.GetReferences())
                {
                    var target = model.Objects.Get(refEntry.To);
                    if (target == null || string.IsNullOrEmpty(target.Name)) continue;
                    if (string.Equals(target.Name, userObj.Name, StringComparison.OrdinalIgnoreCase)) continue;

                    if (IsUserSpace(target))
                    {
                        if (seen.Add(target.Name)) refs.Add(target.Name);
                    }
                    else if (!frameworkUsed.ContainsKey(target.Key))
                    {
                        frameworkUsed[target.Key] = (target, userObj.Name);
                    }
                }
                userRefs[userObj.Key] = refs;
            }

            // El source/rules de los objetos del usuario viaja en el MISMO payload: sin esto,
            // el LLM gatea la KB con decenas de get_source_part/get_rules_part (una vuelta
            // LLM↔MCP por objeto) y la generación del reporte revienta el timeout.
            // Qué contenido viaja por vista: la funcional necesita comportamiento visible
            // (events, formLayout, rules de negocio); la técnica necesita implementación
            // (source, rules/parm). Mandar todo junto duplica el payload y en KBs grandes
            // el LLM se pasa del timeout solo por re-leer contexto (corrida 13:55: 100KB).
            bool wantSource = !funcional;
            bool wantEvents = !tecnica;
            bool wantForm   = !tecnica;

            object ToIndexEntry(KBObject o, string usedBy, List<string> references, bool withContent)
            {
                var type = o.TypeDescriptor?.Name ?? o.Type.ToString();
                string source = null, rules = null, events = null, formLayout = null;
                CodeInsightsExtractor.Complexity complexity = null;
                List<string> userMessages = null;
                bool usesSession = false;
                bool usesSubmit = false;

                if (withContent)
                {
                    var availableParts = KbObjectPartRegistry.GetParts(type);
                    try
                    {
                        // Contenido COMPLETO (sin truncar) para el análisis por patrón — la
                        // versión truncada de abajo es solo lo que viaja en el payload de texto.
                        string fullSource = wantSource && availableParts.Contains(GxPart.Source)
                            ? GetSourcePartTool.GetSourceCode(o) : null;
                        string fullRules = availableParts.Contains(GxPart.Rules)
                            ? o.Parts.Get<RulesPart>()?.Source : null;
                        string fullEvents = wantEvents && availableParts.Contains(GxPart.Events)
                            ? o.Parts.Get<EventsPart>()?.Source : null;

                        source = Truncate(fullSource, 3000);
                        rules  = Truncate(fullRules, 800);
                        // Eventos: de aquí salen los flujos de UI reales (qué hace cada botón).
                        events = Truncate(fullEvents, 1800);
                        // Layout del form: para wireframes/mockups en la vista funcional.
                        if (wantForm && availableParts.Contains(GxPart.WebForm))
                            formLayout = Truncate(FormLayoutParser.Parse(
                                o.Parts.Get<WebFormPart>()?.Document?.OuterXml), 1500);

                        // Complejidad/tamaño y uso de sesión: concepto técnico (código real).
                        if (tecnica || view.Length == 0)
                        {
                            complexity = CodeInsightsExtractor.AnalyzeComplexity(fullSource, fullRules);
                            usesSession = CodeInsightsExtractor.UsesSession(fullSource, fullRules);
                            usesSubmit = CodeInsightsExtractor.UsesSubmit(fullSource, fullRules);
                        }
                        // Mensajes al usuario: concepto funcional (qué ve el usuario ante error).
                        if (funcional || view.Length == 0)
                            userMessages = CodeInsightsExtractor.ExtractUserMessages(fullRules, fullEvents);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"full_kb: no se pudo leer contenido de '{o.Name}': {ex.Message}");
                    }
                }
                return new
                {
                    name        = o.Name,
                    type,
                    description = o.Description,
                    module      = o.Module?.Name,
                    usedBy,
                    references,
                    source,
                    rules,
                    events,
                    formLayout,
                    complexity,
                    userMessages,
                    usesSession,
                    usesSubmit,
                    lastUpdate  = o.LastUpdate.ToString("yyyy-MM-dd")
                };
            }

            var userIndex = userObjects
                .Take(maxObjects)
                .Select(o => ToIndexEntry(o, null,
                    userRefs.TryGetValue(o.Key, out var r) ? r : new List<string>(),
                    withContent: true))
                .ToList();

            int remaining = Math.Max(0, maxObjects - userIndex.Count);
            var frameworkIndex = frameworkUsed.Values
                .Take(remaining)
                .Select(f => ToIndexEntry(f.Obj, f.UsedBy, new List<string>(), withContent: false))
                .ToList();

            // Lo instalado y no usado: solo conteos, para la línea de resumen del reporte.
            var includedKeys = new HashSet<EntityKey>(userObjects.Select(o => o.Key)
                .Concat(frameworkUsed.Keys));
            var excluded = all.Where(o => !includedKeys.Contains(o.Key)).ToList();
            var excludedByModule = excluded
                .GroupBy(o => o.Module?.Name ?? "(sin módulo)")
                .Select(g => new { module = g.Key, count = g.Count() })
                .OrderByDescending(g => g.count)
                .ToList();

            bool truncated = userObjects.Count > userIndex.Count
                          || frameworkUsed.Count > frameworkIndex.Count;

            // DIAGNÓSTICO TEMPORAL: verificar la invariante total = user + frameworkUsed +
            // excluded (bug reportado 2026-07-14: el reporte técnico mostró 22+557=579 —o sea
            // frameworkUsed=0— en la Ficha técnica, pero un diagrama de módulos con 2 entradas
            // en la sección de Arquitectura del MISMO reporte).
            Log.Warn($"[full_kb DIAGNÓSTICO] totalObjects={all.Count} userObjects={userObjects.Count} " +
                     $"frameworkUsed={frameworkUsed.Count} excluded={excluded.Count} " +
                     $"suma={userObjects.Count + frameworkUsed.Count + excluded.Count} " +
                     $"frameworkUsedModules=[{string.Join(",", frameworkUsed.Values.Select(f => f.Obj.Module?.Name).Distinct())}]");

            // Patrones/frameworks reconocidos entre los módulos REALMENTE usados por la
            // solución (frameworkUsed) — solo nombre, sin inventar nada que no esté instalado.
            var detectedPatterns = DetectPatterns(
                frameworkUsed.Values.Select(f => f.Obj.Module?.Name));

            // Diagrama de dependencias entre módulos: qué módulos instalados usa realmente la
            // solución (Root → módulo externo), armado EN CÓDIGO desde frameworkUsed — no hay
            // invención de relaciones que la KB no tenga.
            var rootModuleName = rootModule?.Name ?? "Solución";
            var externalModuleNames = frameworkUsed.Values
                .Select(f => f.Obj.Module?.Name)
                .Where(m => !string.IsNullOrEmpty(m))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
                .ToList();
            string moduleDependencyDiagram = externalModuleNames.Count == 0
                ? null
                : "root: { label: \"" + rootModuleName.Replace("\"", "'") + "\" }\n" +
                  string.Join("\n", externalModuleNames.Select((m, i) =>
                      $"mod{i}: {{ label: \"{m.Replace("\"", "'")}\" }}\nroot -> mod{i}"));

            // Métricas de complejidad para la sección Calidad del Modelo: fan-in/fan-out
            // sobre el grafo ya calculado (userRefs) — datos duros, sin costo extra de SDK.
            var fanIn = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var refs in userRefs.Values)
                foreach (var target in refs)
                    fanIn[target] = (fanIn.TryGetValue(target, out var c) ? c : 0) + 1;

            var metricRows = userObjects
                .Select(o => new
                {
                    name   = o.Name,
                    fanOut = userRefs.TryGetValue(o.Key, out var r) ? r.Count : 0,
                    fanIn  = fanIn.TryGetValue(o.Name, out var fi) ? fi : 0
                })
                .ToList();

            // Una Transacción y su Tabla de almacenamiento comparten el mismo Name en GeneXus
            // (dos KBObjects distintos, mismo string) — el grafo de dependencias se arma por
            // nombre, así que hay que elegir uno solo por nombre. Se prioriza el objeto que NO
            // es Table (la Transacción es la que aporta al grafo/diagrama; la Table es solo su
            // storage). Bug confirmado 2026-07-14: KB con Transacción+Tabla "Proveedor".
            var preferredByName = new Dictionary<string, KBObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in userObjects)
            {
                string TypeName(KBObject x) => x.TypeDescriptor?.Name ?? x.Type.ToString();

                if (preferredByName.TryGetValue(o.Name, out var existing))
                {
                    bool existingIsTable = TypeName(existing) == "Table";
                    bool currentIsTable  = TypeName(o) == "Table";
                    if (existingIsTable && !currentIsTable)
                    {
                        Log.Warn($"[full_kb] Nombre duplicado '{o.Name}': se descarta Table, se usa {TypeName(o)}.");
                        preferredByName[o.Name] = o;
                    }
                    else
                    {
                        Log.Warn($"[full_kb] Nombre duplicado '{o.Name}': se descarta {TypeName(o)}, se conserva {TypeName(existing)}.");
                    }
                }
                else
                {
                    preferredByName[o.Name] = o;
                }
            }
            var preferredKeys = new HashSet<EntityKey>(preferredByName.Values.Select(o => o.Key));

            // Grafo de dependencias y diagrama de clases armados EN CÓDIGO desde el SDK, no
            // redactados por el LLM: elimina relaciones inventadas/omitidas y ahorra tokens
            // (importa sobre todo con modelos gratis/débiles, con poco contexto). El LLM debe
            // insertar estos bloques tal cual, sin redactarlos de nuevo (ver Description punto 4).
            var nodeTypes = preferredByName.Values.ToDictionary(o => o.Name,
                o => o.TypeDescriptor?.Name ?? o.Type.ToString(), StringComparer.OrdinalIgnoreCase);
            var nameRefs = userRefs
                .Where(kv => preferredKeys.Contains(kv.Key))
                .Select(kv => (Name: model.Objects.Get(kv.Key)?.Name, Refs: kv.Value))
                .Where(t => t.Name != null)
                .ToDictionary(t => t.Name, t => t.Refs, StringComparer.OrdinalIgnoreCase);
            var depGraph = DependencyGraphBuilder.Build(nodeTypes, nameRefs);
            string classDiagram = funcional
                ? null
                : ClassDiagramBuilder.Build(userObjects);
            string navigationDiagram = DependencyGraphBuilder.BuildUiNavigationMap(nodeTypes, nameRefs);

            var metrics = new
            {
                mostReferenced = metricRows.Where(m => m.fanIn > 0)
                    .OrderByDescending(m => m.fanIn).Take(10).ToList(),
                mostDependencies = metricRows.Where(m => m.fanOut > 0)
                    .OrderByDescending(m => m.fanOut).Take(10).ToList(),
                orphans = metricRows.Where(m => m.fanIn == 0 && m.fanOut == 0)
                    .Select(m => m.name).ToList(),
                cycles = depGraph.Cycles
            };

            // Actividad reciente: qué se tocó últimamente (LastUpdate del SDK).
            var recentActivity = userObjects
                .OrderByDescending(o => o.LastUpdate)
                .Take(10)
                .Select(o => new
                {
                    name       = o.Name,
                    type       = o.TypeDescriptor?.Name ?? o.Type.ToString(),
                    lastUpdate = o.LastUpdate.ToString("yyyy-MM-dd HH:mm")
                })
                .ToList();

            var payload = new
            {
                totalObjects      = all.Count,
                truncated,
                userObjects       = userIndex,
                frameworkUsed     = frameworkIndex,
                excludedInstalled = new
                {
                    total    = excluded.Count,
                    byModule = excludedByModule,
                    note     = "Objetos de módulos instalados sin referencias desde la solución. " +
                               "No documentar como funcionalidad; mencionar en una sola línea."
                },
                // La funcional no lleva MER/REST/métricas (son de la vista técnica): payload mínimo.
                restServices   = funcional ? null : ScanRestServices(),
                dataModel      = funcional ? null : BuildDataModel(model),
                metrics        = funcional ? null : metrics,
                recentActivity = funcional ? null : recentActivity,

                // Diagramas pre-armados en código (no redactar de nuevo, insertar tal cual):
                // dependencyDiagram = diagrama D2 de dependencias con capas y ciclos marcados;
                // dependencyGraphJson = mismo grafo en JSON, para el bloque ```json-depgraph```
                // que activa la vista interactiva navegable del visor HTML; classDiagram = todos
                // los userObjects con estructura tipada (Transaction/BC, SDT, y cualquiera con
                // VariablesPart), no solo Transaction+SDT.
                dependencyDiagram   = funcional ? null : depGraph.Diagram,
                dependencyGraphJson = funcional ? null : depGraph.GraphJson,
                classDiagram        = funcional ? null : classDiagram,
                moduleDependencyDiagram = funcional ? null : moduleDependencyDiagram,
                // dataModelDiagram = tablas 'shape: sql_table' + relaciones, armadas en código
                // desde el mismo dataModel de arriba — antes se le pedía al LLM que lo redactara
                // a mano y el color de cabecera (style.font-color) no quedaba aplicado de forma
                // confiable (bug real 2026-07-16, tecnico_diagrama_5.svg); ahora es determinístico.
                dataModelDiagram    = funcional ? null : DataModelDiagramBuilder.Build(model),

                // Mapa de navegación entre pantallas (solo objetos UI): útil en ambas vistas
                // (wireframes en la funcional, arquitectura en la técnica), pre-armado en código.
                navigationDiagram = navigationDiagram,

                // Patrones/frameworks reconocidos entre los módulos usados (K2BTools, etc.).
                detectedPatterns = funcional ? null : detectedPatterns,

                // Solo NOMBRES de claves de appSettings del Web.config — nunca valores.
                configKeys = funcional ? null : ScanConfigKeys()
            };

            _cacheByKey[cacheKey] = (DateTime.UtcNow, payload);
            return ToolResult.Ok(payload);
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= max) return s;
            return s.Substring(0, max) + "\n… [truncado]";
        }

        // ── Patrones/frameworks reconocidos ──────────────────────────────────

        // Nombres de módulos conocidos de librerías/patrones GeneXus frecuentes. Coincidencia
        // por substring (case-insensitive) contra el nombre real del módulo instalado — nunca
        // se inventa un patrón que no esté entre los módulos efectivamente usados.
        private static readonly string[] KnownPatternModules =
        {
            "K2B", "WorkWithPlus", "WorkWith Plus", "GAM", "GXflow", "GXFlow",
            "Unanimo", "SmartDevice", "Chatbot", "GeneXusAI", "AI Companion"
        };

        /// <summary>
        /// Reconoce, entre los módulos REALMENTE usados por la solución (frameworkUsed), cuáles
        /// coinciden con patrones/frameworks GeneXus conocidos — dato de la Ficha Técnica porque
        /// impacta directo el mantenimiento (feedback del reporte: "detalla K2BTools, WorkWithPlus").
        /// </summary>
        private static List<string> DetectPatterns(IEnumerable<string> usedModuleNames)
        {
            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var moduleName in usedModuleNames)
            {
                if (string.IsNullOrEmpty(moduleName)) continue;
                foreach (var pattern in KnownPatternModules)
                {
                    if (moduleName.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0
                        && seen.Add(moduleName))
                    {
                        found.Add(moduleName);
                        break;
                    }
                }
            }
            return found;
        }

        // ── Modelo de datos (MER de la base de datos completa) ──────────────

        /// <summary>
        /// Extrae el modelo físico completo de la BD: todas las tablas de la KB con sus
        /// atributos (PK/FK) y relaciones hacia las tablas superordinadas (FK → padre).
        /// En GeneXus las tablas nacen de las Transactions, así que este ES el MER de la
        /// aplicación — no se filtra por módulo. APIs verificadas por reflexión contra
        /// Artech.Genexus.Common.dll 18U14: Table.GetAll, TableStructure (PrimaryKey,
        /// ForeignKeyAttributes, Attributes), SuperordinatedTables, AssociatedTransactions.
        /// </summary>
        private List<object> BuildDataModel(KBModel model)
        {
            var result = new List<object>();
            try
            {
                foreach (var table in Table.GetAll(model))
                {
                    var structure = table.TableStructure;

                    var fkNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (structure?.ForeignKeyAttributes != null)
                        foreach (TableAttribute fk in structure.ForeignKeyAttributes)
                            fkNames.Add(fk.Name);

                    var attributes = new List<object>();
                    if (structure?.Attributes != null)
                    {
                        foreach (TableAttribute ta in structure.Attributes)
                        {
                            attributes.Add(new
                            {
                                name         = ta.Name,
                                dataType     = ta.Attribute?.Type.ToString(),
                                isPrimaryKey = ta.IsKey,
                                isForeignKey = fkNames.Contains(ta.Name)
                            });
                        }
                    }

                    // FK → tabla padre: la relación del MER sale de las superordinadas.
                    var referencesTo = new List<string>();
                    if (table.SuperordinatedTables != null)
                        foreach (Artech.Genexus.Common.TableRelation rel in table.SuperordinatedTables)
                            if (rel.RelatedTable != null)
                                referencesTo.Add(rel.RelatedTable.Name);

                    var transactions = new List<string>();
                    if (table.AssociatedTransactions != null)
                        foreach (Artech.Genexus.Common.Objects.Transaction trn in table.AssociatedTransactions)
                            transactions.Add(trn.Name);

                    result.Add(new
                    {
                        table                  = table.Name,
                        description            = table.Description,
                        associatedTransactions = transactions,
                        attributes,
                        referencesTo
                    });
                }
            }
            catch (Exception ex)
            {
                // El MER es best-effort: si el SDK falla en una KB sin tablas o corrupta,
                // el resto del reporte sigue valiendo.
                Log.Warn($"Error extrayendo el modelo de datos (MER): {ex.Message}");
            }
            return result;
        }

        // ── Servicios REST (OpenAPI/Swagger del environment) ────────────────

        /// <summary>
        /// Lee las especificaciones OpenAPI/Swagger (.yaml) que GeneXus genera en la carpeta
        /// web del environment al exponer objetos como servicios REST. Dato real del deploy:
        /// si no hay archivos, la KB no expone servicios REST (o nunca se generaron).
        /// </summary>
        private List<object> ScanRestServices()
        {
            var services = new List<object>();
            try
            {
                var envDir = DesignStore.ResolveEnvDir();
                if (string.IsNullOrEmpty(envDir)) return services;

                var webDir = Path.Combine(envDir, "web");
                if (!Directory.Exists(webDir)) return services;

                foreach (var file in Directory.GetFiles(webDir, "*.yaml", SearchOption.TopDirectoryOnly))
                {
                    string content;
                    try { content = File.ReadAllText(file); }
                    catch (Exception ex)
                    {
                        Log.Warn($"No se pudo leer la especificación swagger '{file}': {ex.Message}");
                        continue;
                    }

                    if (content.IndexOf("openapi", StringComparison.OrdinalIgnoreCase) < 0
                        && content.IndexOf("swagger", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    services.Add(new
                    {
                        file      = Path.GetFileName(file),
                        endpoints = ParseSwaggerEndpoints(content)
                    });
                }
            }
            catch (Exception ex)
            {
                // El escaneo de swagger es best-effort: no aborta la documentación.
                Log.Warn($"Error escaneando servicios REST del environment: {ex.Message}");
            }
            return services;
        }

        // ── Claves de configuración (Web.config del environment) ────────────

        /// <summary>
        /// Lee el Web.config del environment activo y devuelve SOLO los nombres de las claves
        /// de appSettings — NUNCA los valores (mostrar un connection string o API key real en
        /// el reporte sería una fuga de credenciales). Sirve para la sección Seguridad y
        /// Despliegue: qué está externalizado a configuración vs. hardcodeado en el código.
        /// </summary>
        private List<string> ScanConfigKeys()
        {
            var keys = new List<string>();
            try
            {
                var envDir = DesignStore.ResolveEnvDir();
                if (string.IsNullOrEmpty(envDir)) return keys;

                var webConfig = Path.Combine(envDir, "web", "Web.config");
                if (!File.Exists(webConfig))
                    webConfig = Path.Combine(envDir, "Web.config");
                if (!File.Exists(webConfig)) return keys;

                var doc = new System.Xml.XmlDocument();
                doc.Load(webConfig);
                var nodes = doc.SelectNodes("//appSettings/add[@key]");
                if (nodes == null) return keys;

                foreach (System.Xml.XmlNode node in nodes)
                {
                    var key = node.Attributes?["key"]?.Value;
                    if (!string.IsNullOrEmpty(key)) keys.Add(key);
                }
            }
            catch (Exception ex)
            {
                // Best-effort: si no hay Web.config accesible, el resto del reporte sigue valiendo.
                Log.Warn($"Error escaneando claves de configuración del Web.config: {ex.Message}");
            }
            return keys;
        }

        /// <summary>
        /// Extrae de la sección paths de un YAML OpenAPI: path, métodos HTTP, parámetros
        /// (nombre + ubicación) y códigos de respuesta — lo que exige la especificación de
        /// servicios del reporte técnico.
        /// </summary>
        private static List<object> ParseSwaggerEndpoints(string yaml)
        {
            var endpoints = new List<object>();
            bool inPaths = false, inParameters = false, inResponses = false;
            string currentPath = null, currentParamName = null;
            var currentMethods = new List<string>();
            var currentParams = new List<string>();
            var currentResponses = new List<string>();

            void FlushCurrent()
            {
                if (currentPath != null)
                    endpoints.Add(new
                    {
                        path       = currentPath,
                        methods    = currentMethods.ToArray(),
                        parameters = currentParams.Distinct().ToArray(),
                        responses  = currentResponses.Distinct().ToArray()
                    });
                currentPath = null;
                currentMethods = new List<string>();
                currentParams = new List<string>();
                currentResponses = new List<string>();
                inParameters = inResponses = false;
                currentParamName = null;
            }

            foreach (var rawLine in yaml.Split('\n'))
            {
                var line = rawLine.TrimEnd('\r');

                if (Regex.IsMatch(line, @"^paths\s*:")) { inPaths = true; continue; }
                if (!inPaths) continue;

                // Otra sección top-level (components:, servers:, ...) cierra paths.
                if (line.Length > 0 && !char.IsWhiteSpace(line[0])) { FlushCurrent(); break; }

                var pathMatch = Regex.Match(line, @"^\s{1,3}(/[^\s:]*)\s*:");
                if (pathMatch.Success)
                {
                    FlushCurrent();
                    currentPath = pathMatch.Groups[1].Value;
                    continue;
                }
                if (currentPath == null) continue;

                var methodMatch = Regex.Match(line,
                    @"^\s+(get|post|put|delete|patch|head|options)\s*:", RegexOptions.IgnoreCase);
                if (methodMatch.Success)
                {
                    currentMethods.Add(methodMatch.Groups[1].Value.ToLowerInvariant());
                    inParameters = inResponses = false;
                    continue;
                }

                if (Regex.IsMatch(line, @"^\s+parameters\s*:")) { inParameters = true; inResponses = false; continue; }
                if (Regex.IsMatch(line, @"^\s+responses\s*:"))  { inResponses = true; inParameters = false; continue; }
                if (Regex.IsMatch(line, @"^\s+(requestBody|summary|operationId|tags|security)\s*:"))
                { inParameters = inResponses = false; }

                if (inParameters)
                {
                    var nameMatch = Regex.Match(line, @"^\s+-?\s*name\s*:\s*(\S+)");
                    if (nameMatch.Success) { currentParamName = nameMatch.Groups[1].Value; continue; }
                    var inMatch = Regex.Match(line, @"^\s+in\s*:\s*(\S+)");
                    if (inMatch.Success && currentParamName != null)
                    {
                        currentParams.Add($"{currentParamName} ({inMatch.Groups[1].Value})");
                        currentParamName = null;
                    }
                }
                else if (inResponses)
                {
                    var codeMatch = Regex.Match(line, @"^\s+['""]?(\d{3}|default)['""]?\s*:");
                    if (codeMatch.Success) currentResponses.Add(codeMatch.Groups[1].Value);
                }
            }
            FlushCurrent();
            return endpoints;
        }
    }
}
