using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GxBrain.Core.Models;
using GxBrain.Core.Validation;
using GxBrain.Logging;

namespace GxBrain.Cortex.Context
{
    public interface IAgentLoader
    {
        IReadOnlyList<AgentDefinition> GetAgentsFor(AgentTrigger trigger, string objectType);
        IReadOnlyList<AgentDefinition> All { get; }
        IReadOnlyList<AgentDefinition> GetUnmarkedAgents();
    }

    // Carga AgentDefinition desde Markdown con front-matter, en dos niveles que se SUMAN (nunca se
    // reemplazan entre sí): Plugins/knowledge/agents/ (todas las KB) y {gxBrainDir}/agents/ (una KB
    // puntual) — mismo criterio exacto que KnowledgeLoader aplica a rag/skill. Front-matter parseado
    // a mano (formato fijo y chico: name/trigger/objectTypes/tools) — no amerita traer una
    // dependencia YAML nueva al proyecto para esto.
    public sealed class AgentLoader : IAgentLoader
    {
        private static readonly GxLogger Log = GxLogger.For<AgentLoader>();

        private readonly List<AgentDefinition> _agents = new List<AgentDefinition>();

        public IReadOnlyList<AgentDefinition> All => _agents.AsReadOnly();

        public AgentLoader(string pluginKnowledgePath, string gxBrainDir)
        {
            if (!string.IsNullOrEmpty(pluginKnowledgePath))
                LoadFolder(Path.Combine(pluginKnowledgePath, "agents"));

            if (!string.IsNullOrEmpty(gxBrainDir))
                LoadFolder(Path.Combine(gxBrainDir, "agents"));
        }

        public IReadOnlyList<AgentDefinition> GetAgentsFor(AgentTrigger trigger, string objectType)
        {
            return _agents
                .Where(a => a.IsValid && a.Trigger == trigger && a.AppliesToType(objectType))
                .ToList()
                .AsReadOnly();
        }

        public IReadOnlyList<AgentDefinition> GetUnmarkedAgents()
        {
            return _agents
                .Where(a => a.IsValid && !a.HasGxBrainMarker)
                .ToList()
                .AsReadOnly();
        }

        // Best-effort, igual criterio que KnowledgeLoader.LoadCustomKnowledge: un .md malformado o
        // ilegible se salta con Log.Warn, nunca tumba la carga del resto.
        private void LoadFolder(string folder)
        {
            if (!Directory.Exists(folder)) return;

            foreach (var file in Directory.GetFiles(folder, "*.md").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                if (string.Equals(Path.GetFileName(file), "README.md", StringComparison.OrdinalIgnoreCase)) continue;

                try
                {
                    var content = File.ReadAllText(file, Encoding.UTF8);
                    var hasMarker = !string.IsNullOrEmpty(content) && content.Contains("# @gxbrain");
                    var agent = ParseAgent(content, file);
                    if (agent == null) continue;
                    agent.HasGxBrainMarker = hasMarker;
                    if (agent.Trigger == AgentTrigger.Unknown)
                    {
                        Log.Warn($"[AgentLoader] '{file}': trigger desconocido en front-matter — agente ignorado.");
                        continue;
                    }
                    // Validación de definición (AgentDefinitionValidator, reglas R1-R5).
                    // Se hace aquí, después de parsear pero antes de agregar a _agents, para que
                    // el validador tenga visibilidad de los agentes YA cargados (necesario para R4).
                    var violations = AgentDefinitionValidator.Validate(agent, _agents.AsReadOnly());
                    if (violations.Count > 0)
                    {
                        agent.IsValid = false;
                        agent.InvalidReason = string.Join(" | ", violations);
                        Log.Warn($"[AgentLoader] Agente '{agent.Name}' cargado pero INVALIDO ({agent.InvalidReason}) — no se ejecutará.");
                    }
                    _agents.Add(agent);
                    Log.Info($"[AgentLoader] Agente '{agent.Name}' cargado ({agent.Trigger}) desde '{file}'." +
                        (agent.IsValid ? "" : " [INVALIDO — ver /agent list]"));
                }
                catch (Exception ex)
                {
                    Log.Warn($"[AgentLoader] No se pudo cargar '{file}': {ex.Message}");
                }
            }
        }

        // Front-matter delimitado por '---'. Si la primera línea empieza con
        // "<!-- @gxbrain" o "# @gxbrain", se la saltea como marcador invisible.
        // Público (no solo uso interno de LoadFolder): el wizard de /agent new (GxBrainCoordinator)
        // re-parsea con ESTA MISMA función el .md que genera el LLM antes de persistirlo, para
        // detectar de entrada cualquier campo que el LLM haya escrito en un formato que este parser
        // no entienda (bug real reproducido: tools en YAML multilínea con guiones perdía los 3 tools
        // declarados y el agente quedaba INVALID sin que nadie lo notara — ver R5 en
        // AgentDefinitionValidator). Sin este método público, esa verificación habría requerido
        // duplicar la lógica de parseo en el proyecto del wizard.
        public static AgentDefinition ParseAgent(string content, string sourcePath)
        {
            if (string.IsNullOrWhiteSpace(content)) return null;

            var lines = content.Replace("\r\n", "\n").Split('\n');
            int startLine = 0;
            // Bug real corregido (2026-07-29): faltaban llaves — el "if" de abajo quedaba como
            // cuerpo de este, así que el salteo del marcador nunca avanzaba startLine, y encima
            // el chequeo obligatorio de "primera línea == ---" quedaba inactivo salvo que el
            // archivo empezara justo con el marcador.
            if (lines.Length > 0 && lines[0].TrimStart().StartsWith("# @gxbrain"))
            {
                startLine = 1;
            }
            if (lines.Length <= startLine || lines[startLine].Trim() != "---") return null;

            int endIdx = -1;
            for (int i = startLine + 1; i < lines.Length; i++)
            {
                if (lines[i].Trim() == "---") { endIdx = i; break; }
            }

            int bodyStartIdx;
            if (endIdx >= 0)
            {
                bodyStartIdx = endIdx + 1;
            }
            else
            {
                // Fallback tolerante (bug real reproducido 2026-07-29 con el wizard de agentes,
                // modelo deepseek-v4-flash-free): el LLM a veces omite el "---" de cierre del
                // front-matter cuando el cuerpo arranca con un encabezado Markdown. En vez de
                // descartar toda la definición (perdiendo 'name' pese a estar presente), se corta
                // el front-matter en la primera línea que ya no sea una clave reconocida ni
                // continuación de lista YAML.
                var knownKeys = new HashSet<string> { "name", "trigger", "objecttypes", "tools", "commented", "depends_on" };
                endIdx = lines.Length;
                for (int i = startLine + 1; i < lines.Length; i++)
                {
                    var trimmedLine = lines[i].Trim();
                    if (trimmedLine.Length == 0) { endIdx = i; break; }
                    if (trimmedLine.StartsWith("-")) continue;
                    var ci = trimmedLine.IndexOf(':');
                    var k = ci > 0 ? trimmedLine.Substring(0, ci).Trim().ToLowerInvariant() : null;
                    if (k == null || !knownKeys.Contains(k)) { endIdx = i; break; }
                }
                bodyStartIdx = endIdx;
            }

            var agent = new AgentDefinition { SourcePath = sourcePath };
            for (int i = startLine + 1; i < endIdx; i++)
            {
                var line = lines[i];
                var colonIdx = line.IndexOf(':');
                if (colonIdx <= 0) continue;

                var key = line.Substring(0, colonIdx).Trim().ToLowerInvariant();
                var value = line.Substring(colonIdx + 1).Trim();

                // Lista YAML multilínea ("tools:\n  - a\n  - b"): si el valor en la MISMA línea
                // que la clave quedó vacío, las líneas siguientes que empiezan con "-" se acumulan
                // como items y se saltan del loop principal. Sin esto, esas líneas (sin ':') caían
                // en el "continue" de arriba y los items se perdían en silencio — bug real
                // reproducido con un agente generado por /agent new (ver comentario del método).
                List<string> multilineItems = null;
                if (string.IsNullOrEmpty(value) &&
                    (key == "tools" || key == "objecttypes" || key == "depends_on"))
                {
                    multilineItems = new List<string>();
                    int j = i + 1;
                    while (j < endIdx)
                    {
                        var trimmedNext = lines[j].TrimStart();
                        if (!trimmedNext.StartsWith("-")) break;
                        var item = trimmedNext.Substring(1).Trim().Trim('"', '\'');
                        if (!string.IsNullOrEmpty(item)) multilineItems.Add(item);
                        j++;
                    }
                    if (multilineItems.Count > 0) i = j - 1;
                    else multilineItems = null;
                }

                switch (key)
                {
                    case "name":
                        agent.Name = value;
                        break;
                    case "trigger":
                        agent.Trigger = ParseTrigger(value);
                        break;
                    case "objecttypes":
                        agent.ObjectTypes = multilineItems ?? ParseList(value);
                        break;
                    case "tools":
                        var tools = multilineItems ?? ParseList(value);
                        var legacyRead = tools.Any(t => string.Equals(t, "read", StringComparison.OrdinalIgnoreCase));
                        var legacyWrite = tools.Any(t => string.Equals(t, "write", StringComparison.OrdinalIgnoreCase));
                        if (legacyRead || legacyWrite || tools.Count == 0)
                        {
                            agent.CanRead = legacyRead;
                            agent.CanWrite = legacyWrite;
                        }
                        else
                        {
                            var concrete = tools
                                .Where(t => !string.Equals(t, "read", StringComparison.OrdinalIgnoreCase)
                                         && !string.Equals(t, "write", StringComparison.OrdinalIgnoreCase))
                                .ToList();
                            agent.DeclaredTools = concrete;
                            agent.CanRead = true;
                            agent.CanWrite = concrete.Any(t =>
                                t.StartsWith("gxbrain_add", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_create", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_delete", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_rename", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_set_", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_update", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_remove", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_save", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_apply", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_import", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_export", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_cleanup", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_suggest", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("gxbrain_validate", StringComparison.OrdinalIgnoreCase));
                        }
                        break;
                    case "depends_on":
                        agent.DependsOn = multilineItems ?? ParseList(value);
                        break;
                    case "commented":
                        agent.Commented = ParseBool(value, true);
                        break;
                        // Claves desconocidas se ignoran silenciosamente — permite extender el
                        // front-matter en el futuro sin romper agentes ya escritos.
                }
            }

            agent.Instructions = string.Join("\n", lines.Skip(bodyStartIdx)).Trim();

            if (string.IsNullOrWhiteSpace(agent.Name))
            {
                Log.Warn($"[AgentLoader] '{sourcePath}': falta 'name' en el front-matter — agente ignorado.");
                return null;
            }
            return agent;
        }

        private static AgentTrigger ParseTrigger(string value)
        {
            switch ((value ?? "").Trim().ToLowerInvariant())
            {
                case "on_open":   return AgentTrigger.OnOpen;
                case "on_create": return AgentTrigger.OnCreate;
                case "on_modify": return AgentTrigger.OnModify;
                case "on_manual": return AgentTrigger.OnManual;
                default:          return AgentTrigger.Unknown;
            }
        }

        // "[a, b, c]" → ["a","b","c"]. "[]" o vacío → lista vacía (aplica a todos los tipos / sin tools).
        private static List<string> ParseList(string value)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(value)) return result;

            var trimmed = value.Trim();
            if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                trimmed = trimmed.Substring(1, trimmed.Length - 2);

            foreach (var part in trimmed.Split(','))
            {
                var item = part.Trim().Trim('"', '\'');
                if (!string.IsNullOrEmpty(item)) result.Add(item);
            }
            return result;
        }

        // "true"/"false"/"yes"/"no" → bool. Cualquier valor no reconocido → defaultValue.
        private static bool ParseBool(string value, bool defaultValue)
        {
            if (string.IsNullOrWhiteSpace(value)) return defaultValue;
            var v = value.Trim().ToLowerInvariant();
            if (v == "true" || v == "yes" || v == "1") return true;
            if (v == "false" || v == "no" || v == "0") return false;
            return defaultValue;
        }

        // ── Scaffold de agents/ con README — dos niveles, ver AgentLoader (constructor) ────────
        // - {pluginKnowledgePath}/agents/ → GLOBAL: corre en TODAS las KB que usan este plugin.
        // - {gxBrainDir}/agents/ → PARTICULAR: corre solo en ESTA KB puntual.
        // Ambos README se regeneran siempre (documentación, no dato del usuario) y ambos se escriben
        // desde el mismo builder, parametrizado por alcance, para que el texto quede consistente.

        // KB puntual — carpeta agents/ dentro de {gxBrainDir}.
        public static void EnsureAgentsScaffold(string gxBrainDir)
        {
            if (string.IsNullOrEmpty(gxBrainDir)) return;
            try
            {
                var agentsDir = Path.Combine(gxBrainDir, "agents");
                Directory.CreateDirectory(agentsDir);
                File.WriteAllText(Path.Combine(agentsDir, "README.md"), BuildScaffoldReadme(isGlobal: false), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Log.Warn($"[AgentLoader] EnsureAgentsScaffold('{gxBrainDir}'): {ex.Message}");
            }
        }

        // Plugin — carpeta agents/ dentro de {pluginKnowledgePath} (Plugins/knowledge/ una vez desplegado).
        public static void EnsurePluginAgentsScaffold(string pluginKnowledgePath)
        {
            if (string.IsNullOrEmpty(pluginKnowledgePath)) return;
            try
            {
                var agentsDir = Path.Combine(pluginKnowledgePath, "agents");
                Directory.CreateDirectory(agentsDir);
                File.WriteAllText(Path.Combine(agentsDir, "README.md"), BuildScaffoldReadme(isGlobal: true), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Log.Warn($"[AgentLoader] EnsurePluginAgentsScaffold('{pluginKnowledgePath}'): {ex.Message}");
            }
        }

        private static string BuildScaffoldReadme(bool isGlobal)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Agentes personalizados de GxBrain");
            sb.AppendLine();
            if (isGlobal)
            {
                sb.AppendLine("Esta es la carpeta de agentes GLOBAL del plugin (`Plugins/knowledge/agents/`). Todo agente");
                sb.AppendLine("`.md` que pongas aquí corre en TODAS las KB que usan esta instalación de GxBrain, no solo en");
                sb.AppendLine("una puntual. Se SUMA a los agentes PARTICULARES de cada KB (carpeta `agents/` dentro del");
                sb.AppendLine("directorio de GxBrain de esa KB) — nunca los reemplaza ni los deshabilita.");
                sb.AppendLine();
                sb.AppendLine("Usa esta carpeta para reglas que valen para cualquier KB. Para una regla propia de UNA sola KB");
                sb.AppendLine("(convención de nombres del cliente, regla de negocio puntual, etc.), usa la carpeta");
                sb.AppendLine("`agents/` de esa KB en su lugar — ver el README ahí.");
            }
            else
            {
                sb.AppendLine("Esta es la carpeta de agentes PARTICULAR de ESTA KB. Todo agente `.md` que pongas aquí corre");
                sb.AppendLine("solo en ESTA KB, no en otras. Se SUMA a los agentes GLOBALES del plugin");
                sb.AppendLine("(`Plugins/knowledge/agents/`, corren en TODAS las KB) — nunca los reemplaza ni los deshabilita.");
                sb.AppendLine();
                sb.AppendLine("Usa esta carpeta para reglas propias de esta KB puntual (convención de nombres del cliente,");
                sb.AppendLine("regla de negocio de este proyecto, etc.). Para una regla que debería valer en cualquier KB,");
                sb.AppendLine("ponla en la carpeta `agents/` del plugin en su lugar.");
            }
            sb.AppendLine();
            sb.AppendLine("## Convención de nombre");
            sb.AppendLine();
            sb.AppendLine("Un archivo `.md` por agente, nombre libre (ej. `estandar-prefijo-cliente.md`). El nombre del");
            sb.AppendLine("archivo es solo organización — el nombre real del agente es el campo `name` del front-matter.");
            sb.AppendLine();
            sb.AppendLine("## Formato");
            sb.AppendLine();
            sb.AppendLine("    ---");
            sb.AppendLine("    name: nombre-del-agente");
            sb.AppendLine("    trigger: on_open");
            sb.AppendLine("    objectTypes: [Transaction, Procedure]");
            sb.AppendLine("    tools: [gxbrain_get_transaction_attributes, gxbrain_add_transaction_attribute]");
            sb.AppendLine("    commented: true  # true = código comentado; false = activo. Default: true");
            sb.AppendLine("    depends_on: [otro-agente]  # opcional");
            sb.AppendLine("    ---");
            sb.AppendLine();
            sb.AppendLine("    Instrucciones del agente en texto libre: qué debe revisar/hacer, en qué casos actuar,");
            sb.AppendLine("    qué NO hacer. Mismo estilo que le hablarías a GxBrain en el chat.");
            sb.AppendLine();
            sb.AppendLine("## Campos del front-matter");
            sb.AppendLine();
            sb.AppendLine("- `name` (obligatorio): identificador del agente, único por archivo.");
            sb.AppendLine("- `trigger` (obligatorio): cuándo se dispara.");
            sb.AppendLine("  - `on_open` — al abrir el objeto en el IDE (transición cerrado→abierto; un refresh o");
            sb.AppendLine("    re-foco del mismo objeto ya abierto NO lo vuelve a disparar).");
            sb.AppendLine("  - `on_create` — al crearse un objeto nuevo, después de aplicado y grabado.");
            sb.AppendLine("  - `on_modify` — al modificarse y GRABARSE un objeto existente (abrirlo, sin grabar");
            sb.AppendLine("    cambios, no dispara nada).");
            sb.AppendLine("  - Un valor desconocido hace que el agente se ignore (no rompe el arranque).");
            sb.AppendLine("- `objectTypes` (opcional): lista de tipos GeneXus a los que aplica (`Transaction`,");
            sb.AppendLine("  `Procedure`, `WebPanel`, `Panel`, `SDT`, `Table`, etc.). Vacío u omitido = aplica a TODOS");
            sb.AppendLine("  los tipos.");
            sb.AppendLine("- `tools` (obligatorio): lista de nombres EXACTOS de tools gxbrain_* que necesita.");
            sb.AppendLine("  Ej: `[gxbrain_get_transaction_attributes, gxbrain_add_transaction_attribute,");
            sb.AppendLine("  gxbrain_validate_plan]`. CUANTO MÁS ESPECÍFICO, mejor — reduce el contexto");
            sb.AppendLine("  que el LLM recibe y evita cuelgues.");
            sb.AppendLine("  - Formato legacy `[read]` o `[read, write]` todavía funciona pero es INEFICIENTE:");
            sb.AppendLine("    expone TODAS las tools al LLM. Siempre prefiere la lista concreta.");
            sb.AppendLine("- `depends_on` (opcional): lista de nombres de agentes que DEBEN ejecutarse antes que este");
            sb.AppendLine("  sobre el mismo objeto+trigger. El scheduler respeta el orden: si A depende de B, B corre");
            sb.AppendLine("  primero. Si B no existe o está deshabilitado, A se ejecuta igual sin bloquearse.");
            sb.AppendLine("- `commented` (opcional): `true` (default) o `false`.");
            sb.AppendLine("  - `true`: el código y reglas propuestos se insertan COMENTADOS y atribuidos al agente");
            sb.AppendLine("    (`// GxBrain Agente: <nombre> — sugerencia automática...`). El usuario decide si");
            sb.AppendLine("    descomentarlos a mano.");
            sb.AppendLine("  - `false`: el código y reglas se insertan ACTIVOS, aplicándose directo en la KB.");
            sb.AppendLine("    Usar solo cuando el código propuesto ya está verificado y es seguro ejecutarlo.");
            sb.AppendLine("    Las reglas de alcance (ChangesExistingLines) y ValidateAndCorrect siguen corriendo.");
            sb.AppendLine("- `scope` (opcional): no es un campo del front-matter — se determina por la carpeta donde");
            sb.AppendLine("  guardas el archivo .md: `Plugins/knowledge/agents/` para agentes GLOBALES (todas las KB),");
            sb.AppendLine("  `{gxBrainDir}/agents/` para agentes de ESTA KB puntual.");
            sb.AppendLine("- Cuerpo del archivo (después del segundo `---`): las instrucciones del agente, en texto libre.");
            sb.AppendLine();
            sb.AppendLine("## Qué puede hacer un agente hoy");
            sb.AppendLine();
            sb.AppendLine("- Revisar el objeto recién abierto/creado/modificado y proponer una corrección o mejora.");
            sb.AppendLine("- Proponer código nuevo o modificaciones — siempre queda insertado como comentario inerte,");
            sb.AppendLine("  nunca como código activo.");
            sb.AppendLine("- Proponer cambios estructurales (atributo nuevo, variable, etc.) — se aplican directo,");
            sb.AppendLine("  sin pedir aprobación. El agente ya está autorizado por definición.");
            sb.AppendLine("- No proponer nada si no encuentra ningún caso que aplique (no genera ruido en cada apertura).");
            sb.AppendLine();
            sb.AppendLine("## Qué NO hace un agente (por diseño, no es una limitación temporal)");
            sb.AppendLine();
            sb.AppendLine("- Nunca activa código directamente: todo lo que propone entra comentado y atribuido a él.");
            sb.AppendLine("- Nunca hace más ni menos de lo que su archivo `.md` le pide: si su propuesta final toca o");
            sb.AppendLine("  borra código existente en vez de solo agregar, se descarta automáticamente (nunca se");
            sb.AppendLine("  inserta) y se avisa en el chat que ESE agente se salió de su alcance — el problema queda");
            sb.AppendLine("  atribuido al agente, no disfrazado de propuesta normal.");
            sb.AppendLine("- No se dispara manualmente ni por horario en esta versión — solo por los tres eventos de arriba.");
            sb.AppendLine("- No tiene UI propia: se crea, edita o borra el archivo `.md` a mano en esta carpeta.");
            sb.AppendLine();
            sb.AppendLine("## Buenas prácticas para escribir agentes");
            sb.AppendLine();
            sb.AppendLine("- **No uses `create_object` en las instrucciones de un agente.** El agente se ejecuta");
            sb.AppendLine("  cada vez que su trigger se cumple. Si le pides que cree un objeto, lo intentará recrear");
            sb.AppendLine("  en CADA disparo, generando planes duplicados que el validador rechazará. Los objetos de");
            sb.AppendLine("  soporte deben existir en la KB antes de activar el agente.");
            sb.AppendLine("- **Un agente, una responsabilidad.** Cada `.md` debe resolver un solo problema bien");
            sb.AppendLine("  definido. Dos tareas distintas = dos agentes separados.");
            sb.AppendLine("- **Verifica antes de modificar.** El agente no tiene memoria entre ejecuciones. Consulta");
            sb.AppendLine("  siempre el estado actual de la KB antes de proponer cambios (atributos que ya existen,");
            sb.AppendLine("  reglas que ya están escritas, etc.).");
            sb.AppendLine("- **No hardcodees nombres de objetos.** Usa descripciones genéricas que apliquen al");
            sb.AppendLine("  objeto en foco (\"la transacción recién creada\"), no nombres fijos.");
            sb.AppendLine("- **Si ya cumple, no propongas.** Si el objeto ya satisface la regla, responde con");
            sb.AppendLine("  `actions` vacío. Un agente que siempre propone cambios genera ruido innecesario.");
            sb.AppendLine("- **No menciones tools en el cuerpo.** El campo `tools:` del YAML ya declara qué");
            sb.AppendLine("  herramientas usa el agente. Las instrucciones deben ser lenguaje natural de negocio,");
            sb.AppendLine("  sin nombres de tools gxbrain_*. El usuario lee el cuerpo, no el YAML.");
            sb.AppendLine();
            sb.AppendLine("## Ejemplos de agentes posibles");
            sb.AppendLine();
            sb.AppendLine("- **Convención de nombres propia del cliente**: `trigger: on_create`,");
            sb.AppendLine("  `tools: [gxbrain_get_object_properties, gxbrain_check_object_exists]` — valida que");
            sb.AppendLine("  el nombre del objeto siga el estándar interno y avisa si no cumple.");
            sb.AppendLine("- **Regla de negocio obligatoria del proyecto**: `trigger: on_create`,");
            sb.AppendLine("  `objectTypes: [Transaction]`,");
            sb.AppendLine("  `tools: [gxbrain_get_transaction_attributes, gxbrain_get_rules_part, gxbrain_validate_plan]` —");
            sb.AppendLine("  al crear cierta transacción del dominio, propone la regla que este proyecto siempre exige.");
            sb.AppendLine("- **Campo obligatorio (ej. multi-tenant)**: `trigger: on_create`,");
            sb.AppendLine("  `tools: [gxbrain_get_transaction_attributes, gxbrain_add_transaction_attribute,");
            sb.AppendLine("  gxbrain_validate_plan]` — propone agregar el atributo de tenant/empresa a toda");
            sb.AppendLine("  transacción nueva.");
            sb.AppendLine("- **Detección de dato sensible**: `trigger: on_create`,");
            sb.AppendLine("  `tools: [gxbrain_get_transaction_attributes, gxbrain_get_rules_part,");
            sb.AppendLine("  gxbrain_validate_plan]` — detecta atributos tipo tarjeta/contraseña/documento y");
            sb.AppendLine("  propone protegerlos con reglas de seguridad.");
            sb.AppendLine("- **Revisión de buena práctica al abrir**: `trigger: on_open`,");
            sb.AppendLine("  `tools: [gxbrain_get_source_part, gxbrain_check_object_exists]` — ej. For Each sin");
            sb.AppendLine("  \"defined by\", convenciones de nombres, reglas de auditoría.");
            sb.AppendLine("- **Deuda técnica conocida de esta KB**: `trigger: on_open`,");
            sb.AppendLine("  `tools: [gxbrain_get_object_properties]` — compara contra una lista propia de");
            sb.AppendLine("  pendientes de este proyecto y avisa si el objeto abierto está en ella.");
            sb.AppendLine("- **Objeto en migración activa**: `trigger: on_modify`,");
            sb.AppendLine("  `tools: [gxbrain_get_object_properties, gxbrain_get_object_history]` — avisa si se");
            sb.AppendLine("  está tocando un objeto que otro equipo está migrando en paralelo.");
            sb.AppendLine("- **Traducción pendiente**: `trigger: on_modify`,");
            sb.AppendLine("  `objectTypes: [WebPanel, Panel]`,");
            sb.AppendLine("  `tools: [gxbrain_get_form_layout, gxbrain_get_object_properties]` — avisa si se");
            sb.AppendLine("  agregó texto fijo en vez de usar el mecanismo de idiomas.");
            sb.AppendLine();
            sb.AppendLine("Este README se regenera automáticamente al arrancar GxBrain — no lo edites, tus archivos");
            sb.AppendLine("`.md` de agentes no se tocan.");
            return sb.ToString();
        }
    }
}
