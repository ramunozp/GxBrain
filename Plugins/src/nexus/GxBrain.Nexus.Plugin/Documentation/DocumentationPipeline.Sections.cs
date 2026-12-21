using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Documentation
{
    // Definición de las secciones del reporte funcional y técnico — ver DocumentationPipeline.cs
    // para la ejecución (RunView/RunSection) y DocumentationPipeline.Data.cs para los helpers de datos.
    public sealed partial class DocumentationPipeline
    {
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
                        "actores humanos y sistemas externos alrededor). Básate en TODOS los " +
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
                        "técnicos, sistemas externos). Básate en TODOS los grupos de DATOS para " +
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
                // 279KB — porque aquí, a diferencia de SummaryExtras, se pasaba la lista completa
                // sin resumir. 'orphans' y 'sinDescription' tampoco tenían límite (crecen con la
                // cantidad de objetos de la KB). Los tres se acotan aquí igual que mostReferenced/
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
    }
}
