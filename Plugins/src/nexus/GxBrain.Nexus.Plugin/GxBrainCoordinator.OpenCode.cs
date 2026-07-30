using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.Localization;
using GxBrain.Logging;
using GxBrain.Nexus.Panel;
using GxBrain.Nexus.Tools.Context;
using GxBrain.Nexus.Tools.Infrastructure;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Cortex.Context;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Core.Tones;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Tools;
using GxBrain.Memory.SqlServer;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Plugin.Mcp.Diff;
using GxBrain.Sentinel;
using GxBrain.Sentinel.Execution;
using Artech.Architecture.UI.Framework.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {

        // ── REST interno (comunicación entre módulos) ─────────────────────────

        // Arranca el server MCP (lo que opencode llama) en el puerto 5100+hash = el de mcp_port.txt.
        // El mismo HttpListener sirve /context/prompt (el envelope que llegaría al LLM).
        // Idempotente: si ya está iniciado, no re-bindea (evita el doble-bind del puerto).
        private void StartHttpServer(string gxBrainDir)
        {
            if (_mcpServer != null) return;
            int mcpPort = ComputePort(gxBrainDir);

            // Pipeline de escritura (compartido por MCP y por el approve del Chat).
            // _recycleBin/_memory: EnsureSettings() ya corrió antes de acá (ver Lifecycle.Start()),
            // así que si hay connString ambos vienen resueltos. Antes se llamaba new ToolRegistry()
            // sin argumentos → recycleBin/memory quedaban null, las tools de papelera e historial
            // nunca se registraban y delete_object borraba siempre sin pasar por la papelera.
            _toolsWrapper = new GxToolsWrapper(new ToolRegistry(_recycleBin, _memory));
            // _phaseRollback: MISMO RollbackManager que usa PhaseOrchestrator — antes ExecutionEngine
            // armaba uno propio y local, desconectado del que arma "deshacer todas las fases" (bug real,
            // catastrófico: "se revirtieron N fases" no revertía nada). Ver comentario en ExecutionEngine.cs.
            _execEngine   = new ExecutionEngine(_toolsWrapper, _phaseRollback);
            _dryRun       = new DryRunEngine(_toolsWrapper);
            _diffBuilder  = new DiffBuilder(_toolsWrapper);
            _phaseOrch    = new PhaseOrchestrator(_phaseRollback);

            try
            {
                // writeExecutor: las tools de escritura del MCP se rutean por DryRun → Execute (+ diff si es modify).
                // validate_plan/apply_plan: flujo del Terminal (validar+corregir antes de mostrar; diff al aplicar).
                // propose_phases/confirm_phases/get_phase_status/abort_phases: mismo PhaseOrchestrator que el Chat.
                var server = new McpHttpServer(_toolsWrapper, BuildEnvelopeFor, ExecuteWriteAction,
                    ValidatePlanForTerminal, ApplyPlanForTerminal, FlushPendingBatch,
                    ProposePhasesForTerminal, ConfirmPhasesForTerminal, GetPhaseStatusForTerminal, AbortPhasesForTerminal,
                    RunDocsPipelineForTerminal,
                    isAgentCall: () => !_chatTurnActive && _activeBackgroundAgentByObject != null && _activeBackgroundAgentByObject.Count > 0);
                server.Start(_session, mcpPort);
                _mcpServer = server; // solo si Start no tiró (bind OK)
            }
            catch (Exception ex) { Log.Warn("[GxBrain] StartHttpServer (MCP): " + ex.Message); }

            // Motor LLM del Chat: opencode serve (lazy — arranca al primer prompt).
            // El serve lee opencode.json del CWD (gxBrainDir), que apunta a este MCP.
            try
            {
                if (_llmClient == null)
                {
                    // Crear el serve del Sentinel PRIMERO: el SentinelSvc lo necesita y debe
                    // recibir un cliente LLM no-nulo. La creación es lazy (solo arranca al usarse).
                    if (_sentinelLlmClient == null)
                    {
                        int sentinelServePort = ComputeSentinelServePort(gxBrainDir);
                        var runner = new Mcp.Runner.OpenCodeServeRunner();
                        runner.SetPort(sentinelServePort);
                        var client = new Mcp.Runner.OpenCodeHttpClient(runner, null, gxBrainDir);
                        Log.Info($"[GxBrain] Motor LLM del Sentinel listo (serve puerto {sentinelServePort}, CWD {gxBrainDir}).");
                        _sentinelLlmClient = client;
                        _sentinelServeRunner = runner;
                    }

                    EnsureOpencodeConfig(gxBrainDir, mcpPort);
                    int servePort = ComputeServePort(gxBrainDir);
                    _serveRunner = new Mcp.Runner.OpenCodeServeRunner();
                    _serveRunner.SetPort(servePort);
                    _llmClient = new Mcp.Runner.OpenCodeHttpClient(_serveRunner, null, gxBrainDir);
                    // Sentinel necesita el LLM para corregir (camino del approve por lotes). Le damos también
                    // el conocimiento (RAG + skills por tipo) para que corrija con los patrones reales, no a ciegas,
                    // y un KbMemoryAccessor (objeto en foco + relaciones de 1er nivel, acotado) — con un accessor
                    // (no la instancia directa) porque _ctxSvc todavía puede ser null acá y se resuelve recién al
                    // usarse, tomando siempre el ContextService vigente.
                    if (_dryRun != null)
                        // customPath = gxBrainDir ({environment}/web/GxBrain): conocimiento custom del usuario
                        // en rag/ y skill/, se suma al rag/skill base del plugin (KnowledgeLoader.LoadCustomKnowledge).
                        _sentinel = new SentinelSvc(_sentinelLlmClient, _dryRun, new KnowledgeLoader(ComputeKnowledgePath(), gxBrainDir),
                            new KbMemoryAccessor(() => _ctxSvc));
                    Log.Info($"[GxBrain] Motor LLM listo (serve puerto {servePort}, CWD {gxBrainDir}). Arranca al primer prompt.");
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] StartHttpServer (LLM): " + ex.Message); }

            // Motor LLM DEDICADO a los agentes autónomos de KB (D1/C1): segundo proceso 'opencode
            // serve' + su propio cliente HTTP, sobre un puerto propio (banda 6100-6999) derivado del
            // MISMO hash de KB. Apunta a la MISMA carpeta de config (mismo opencode.json, mismo MCP
            // 5100+hash) que el runner del Chat — solo difiere el --port. El chat conserva su proceso
            // y su cliente actuales sin cambios; este es exclusivo del camino de RunAgentCore.
            try
            {
                if (_agentLlmClient == null)
                {
                    // EnsureOpencodeConfig ya corrió arriba (misma config sirve para ambos procesos).
                    int agentServePort = ComputeAgentServePort(gxBrainDir);
                    _agentServeRunner = new Mcp.Runner.OpenCodeServeRunner();
                    _agentServeRunner.SetPort(agentServePort);
                    _agentLlmClient = new Mcp.Runner.OpenCodeHttpClient(_agentServeRunner, null, gxBrainDir);
                    Log.Info($"[GxBrain] Motor LLM de agentes listo (serve puerto {agentServePort}, CWD {gxBrainDir}). Arranca en la primera corrida de agente.");
                }

                if (_agentServePool == null)
                {
                    _agentServePool = new AgentServePool(gxBrainDir, 6400, 3);
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] StartHttpServer (LLM agentes): " + ex.Message); }
        }

        // Puerto del opencode serve: 4100-4999 con el MISMO hash que el MCP (alineados por KB).
        private static int ComputeServePort(string path)
        {
            unchecked
            {
                int h = 23;
                foreach (char c in path ?? string.Empty) h = h * 31 + c;
                return 4100 + Math.Abs(h % 900);
            }
        }

        // Puerto del opencode serve DEDICADO a agentes autónomos: 6100-6999 con el MISMO hash que el
        // Chat (4100-4999) y el MCP (5100-5999) — banda propia, no colisiona con ninguna de las dos
        // (verificación_backend: 4100+899=4999, 5100+899=5999, 6100+899=6999 — bandas disjuntas para
        // cualquier valor de hash % 900).
        private static int ComputeAgentServePort(string path)
        {
            unchecked
            {
                int h = 23;
                foreach (char c in path ?? string.Empty) h = h * 31 + c;
                return 6100 + Math.Abs(h % 900);
            }
        }

        // Puerto del opencode serve DEDICADO al Sentinel: 7100-7999 con el MISMO hash.
        // Banda disjunta: 4100+899=4999, 5100+899=5999, 6100+899=6999, 7100+899=7999.
        private static int ComputeSentinelServePort(string path)
        {
            unchecked
            {
                int h = 23;
                foreach (char c in path ?? string.Empty) h = h * 31 + c;
                return 7100 + Math.Abs(h % 900);
            }
        }

        // Escribe/mergea opencode.json en el CWD del serve con la entrada MCP de GxBrain.
        // Mismo formato que GxBrain.Connect (Terminal), pero automático para el Chat.
        private void EnsureOpencodeConfig(string gxBrainDir, int mcpPort)
        {
            try
            {
                Directory.CreateDirectory(gxBrainDir);
                // Carpetas rag/skill del conocimiento custom del usuario + README explicando la convención
                // <tipo>_<contexto>.md. Ver KnowledgeLoader.LoadCustomKnowledge para cómo se consumen.
                KnowledgeLoader.EnsureCustomKnowledgeScaffold(gxBrainDir);
                // Carpeta agents/ del usuario (agentes autónomos específicos de esta KB, alcance
                // PARTICULAR) + README con la convención. Se suma a Plugins/knowledge/agents/ (alcance
                // GLOBAL, todas las KB) — ver AgentLoader. Ambos README se regeneran siempre.
                AgentLoader.EnsureAgentsScaffold(gxBrainDir);
                AgentLoader.EnsurePluginAgentsScaffold(ComputeKnowledgePath());
                var path = Path.Combine(gxBrainDir, "opencode.json");
                Newtonsoft.Json.Linq.JObject config;
                if (File.Exists(path))
                {
                    var content = File.ReadAllText(path);
                    config = string.IsNullOrWhiteSpace(content)
                        ? new Newtonsoft.Json.Linq.JObject()
                        : Newtonsoft.Json.Linq.JObject.Parse(content);
                }
                else config = new Newtonsoft.Json.Linq.JObject();

                if (!(config["mcp"] is Newtonsoft.Json.Linq.JObject))
                    config["mcp"] = new Newtonsoft.Json.Linq.JObject();

                ((Newtonsoft.Json.Linq.JObject)config["mcp"])["gxbrain"] = new Newtonsoft.Json.Linq.JObject
                {
                    ["type"]    = "remote",
                    ["url"]     = $"http://localhost:{mcpPort}",
                    ["enabled"] = true,
                    ["timeout"] = 600000,
                    // Identifica ante McpHttpServer que estas llamadas vienen del opencode serve que
                    // GxBrain lanza para el Chat — sin esto, el servidor no puede distinguir una
                    // confirmación de fase que llegó por el tool MCP (en vez del botón del panel) de
                    // una que vino de una Terminal externa real, y terminaba tratando al Chat como
                    // Terminal (no auto-avanzaba de fase, quedaba trabado tras la fase 1).
                    ["headers"] = new Newtonsoft.Json.Linq.JObject { ["X-GxBrain-Origin"] = "chat" }
                };

                // Agente liviano para DecomposeIntoPhases: solo tiene que leer el texto del pedido y
                // devolver un array JSON, no necesita tocar la KB. Sin tools, no puede irse a llamar
                // get_context/get_source_part por su cuenta y alargar la llamada más allá del timeout.
                if (!(config["agent"] is Newtonsoft.Json.Linq.JObject))
                    config["agent"] = new Newtonsoft.Json.Linq.JObject();
                ((Newtonsoft.Json.Linq.JObject)config["agent"])[PhaseDecomposeAgent] = new Newtonsoft.Json.Linq.JObject
                {
                    ["description"] = "Descomposición liviana de pedidos complejos en fases (sin acceso a herramientas)",
                    ["tools"] = new Newtonsoft.Json.Linq.JObject
                    {
                        ["gxbrain_*"] = false,
                        ["write"]     = false,
                        ["edit"]      = false,
                        ["bash"]      = false,
                        ["question"]  = false
                    },
                    // Esta tarea es clasificación de texto pura (leer el pedido, devolver un array JSON de
                    // fases) — no resuelve código ni corrige errores, no necesita "pensar" mucho. Bug de
                    // performance real, reproducido (log 2026-07-18): una sola llamada de decomposición
                    // tardó 27.8s y gastó ~4250 tokens de razonamiento sobre un total de ~13800 — la
                    // mayor parte del costo era el modelo "pensando" antes de devolver el JSON.
                    // Bug real #2, reproducido (log 2026-07-18, build 1506): "none" (cero razonamiento)
                    // hizo que deepseek-v4-flash devolviera una respuesta COMPLETAMENTE VACÍA (0 tokens de
                    // salida, "Texto acumulado (0 chars)") para este mismo prompt — la llamada fue rápida
                    // (~4s) pero inútil: GxBrain cayó al modo sin fases porque no había JSON que parsear.
                    // "low" es el próximo escalón por encima de "none" — sigue siendo razonamiento mínimo
                    // (mucho más rápido que el default sin configurar, ~28s) pero sin el modo "cero" que
                    // rompe la respuesta en este modelo. NO aplicar este mismo apagado a la corrección de
                    // Sentinel (SÍ resuelve código real, ahí el razonamiento puede ayudar a acertar).
                    ["reasoningEffort"] = "low"
                };

                // Agente "build" (el que responde el chat real): confirmado con evidencia real (log +
                // storage de opencode) que la causa raíz de los cuelgues de ~520s era la tool nativa
                // 'question' — el modelo, ante una duda de si el usuario ya aprobó un plan, la invoca
                // para preguntar por una UI interactiva que en este flujo HTTP nadie contesta, y el
                // turno queda esperando esa respuesta para siempre. GXBRAIN_COMMON.md ya le prohíbe en
                // texto "preguntar" — esto lo prohíbe también a nivel de herramienta, para que ni
                // pueda invocarla aunque el modelo (sobre todo uno débil) no seiga esa instrucción.
                // write/edit/bash tampoco tienen uso legítimo acá: toda escritura real pasa por las
                // tools gxbrain_* (que quedan habilitadas).
                ((Newtonsoft.Json.Linq.JObject)config["agent"])["build"] = new Newtonsoft.Json.Linq.JObject
                {
                    ["tools"] = new Newtonsoft.Json.Linq.JObject
                    {
                        ["question"] = false,
                        ["write"]    = false,
                        ["edit"]     = false,
                        ["bash"]     = false
                    },
                    // Prueba (2026-07-18): sin este tope, el razonamiento del modelo variaba libremente
                    // entre ~43 y ~10.280 tokens según la llamada (visto en log real), sin ningún control
                    // nuestro — parte de esa variación son picos de latencia real del proveedor, pero
                    // parte es el modelo "pensando" de más en tareas que no lo necesitan. Default "medium":
                    // techo intermedio, menos que el default sin límite pero MÁS que "low"/"none" — a
                    // diferencia de phase-decompose (clasificación de texto pura), este agente SÍ escribe
                    // código GeneXus real y corrige errores reales, así que acá el razonamiento importa
                    // para la calidad del resultado. Configurable por el usuario (combo al lado del
                    // selector de modelo principal — ver setReasoningEffort en PanelWiring.cs).
                    ["reasoningEffort"] = string.IsNullOrWhiteSpace(_reasoningEffort) ? "medium" : _reasoningEffort
                };

                // Agente de fondo para los Agentes/Subagentes autónomos de KB (GxBrainCoordinator.Agents.cs,
                // trigger on_open/on_create/on_modify — el usuario NO está esperando esta llamada de
                // forma interactiva, así que el techo de razonamiento puede ser más bajo que "build"
                // sin que se note como una demora molesta). Pedido explícito del usuario (2026-07-21,
                // probado en vivo): una corrida tardó varios minutos por ciclos de corrección de
                // Sentinel sobre el modelo "pro" con razonamiento medio — "esto tiene que ser super
                // rápido". Mismas tools que 'build' (necesita leer/escribir la KB), pero "low" en vez
                // de medium/config del usuario — un escalón más rápido, sin llegar a "none" (rompe
                // respuestas vacías en algunos modelos, ver bug documentado arriba en phase-decompose).
                ((Newtonsoft.Json.Linq.JObject)config["agent"])[KbAgentBackgroundAgent] = new Newtonsoft.Json.Linq.JObject
                {
                    ["description"] = "Agentes autónomos de KB en segundo plano (revisión/propuesta acotada a un objeto puntual)",
                    ["tools"] = new Newtonsoft.Json.Linq.JObject
                    {
                        ["question"] = false,
                        ["write"]    = false,
                        ["edit"]     = false,
                        ["bash"]     = false
                    },
                    ["reasoningEffort"] = "low"
                };

                // Agente "wizard" para la creación de agentes (/agent new): genera archivos .md.
                // Ve las tools gxbrain_* solo como REFERENCIA (para elegir nombres reales en el YAML),
                // pero NO las ejecuta ni inspecciona la KB. question/write/edit/bash siguen deshabilitadas.
                ((Newtonsoft.Json.Linq.JObject)config["agent"])["wizard"] = new Newtonsoft.Json.Linq.JObject
                {
                    ["description"] = "Wizard de creación de agentes GxBrain (genera archivos .md, tools gxbrain_* visibles como referencia de nombres, no para ejecutar)",
                    ["tools"] = new Newtonsoft.Json.Linq.JObject
                    {
                        ["question"]  = false,
                        ["write"]     = false,
                        ["edit"]      = false,
                        ["bash"]      = false
                    },
                    ["reasoningEffort"] = "low"
                };

                // instructions: opencode carga estos archivos como reglas en cada sesión.
                // Así el LLM sabe que es asistente GeneXus y usa las tools gxbrain_* (Terminal y Chat).
                var instr = config["instructions"] as Newtonsoft.Json.Linq.JArray;
                if (instr == null) { instr = new Newtonsoft.Json.Linq.JArray(); config["instructions"] = instr; }
                void Ensure(string file)
                {
                    if (!instr.Any(t => string.Equals((string)t, file, StringComparison.OrdinalIgnoreCase)))
                        instr.Add(file);
                }
                Ensure(CommonInstructionsFile);

                // Limpiar instrucciones viejas o contradictorias
                for (int i = instr.Count - 1; i >= 0; i--)
                {
                    var s = (string)instr[i];
                    if (string.Equals(s, AgentInstructionsFile, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(s, "GXBRAIN_CHAT.md", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(s, "GXBRAIN_TERMINAL.md", StringComparison.OrdinalIgnoreCase))
                        instr.RemoveAt(i);
                }

                File.WriteAllText(path, config.ToString(Newtonsoft.Json.Formatting.Indented));
                Log.Info($"[GxBrain] opencode.json actualizado en {path} (mcp.gxbrain → localhost:{mcpPort}, instructions).");

                WriteAgentInstructions(gxBrainDir);
            }
            catch (Exception ex) { Log.Warn("[GxBrain] EnsureOpencodeConfig: " + ex.Message); }
        }

        // Escribe/actualiza la API key en el auth.json de opencode (donde opencode REALMENTE lee las keys).
        // Antes GxBrain la guardaba SOLO en su SQL → opencode nunca la usaba. Mezcla con los proveedores
        // existentes (no pisa los demás) y reinicia el serve para que tome la key nueva.
        private void WriteOpencodeAuthKey(string provider, string key)
        {
            if (string.IsNullOrWhiteSpace(provider)) return;
            try
            {
                var authPath = ResolveOpencodeAuthPath();
                if (string.IsNullOrEmpty(authPath)) { Log.Warn("[GxBrain] auth.json de opencode no resuelto — key no propagada."); return; }

                if (!File.Exists(authPath)) Directory.CreateDirectory(Path.GetDirectoryName(authPath));
                var existing = File.Exists(authPath) ? File.ReadAllText(authPath) : null;
                File.WriteAllText(authPath, BuildMergedAuthJson(existing, provider, key));
                Log.Info($"[GxBrain] API key de '{provider}' escrita en el auth.json de opencode ({authPath}).");

                // opencode lee el auth al ARRANCAR el serve → reiniciarlo para que tome la key nueva en el próximo prompt.
                try { _serveRunner?.Stop(); Log.Info("[GxBrain] opencode serve detenido — reinicia con la key nueva en el próximo prompt."); }
                catch (Exception ex) { Log.Warn("[GxBrain] No se pudo reiniciar el serve tras guardar la key: " + ex.Message); }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] WriteOpencodeAuthKey: " + ex.Message); }
        }

        // Mezcla la key del proveedor con el auth.json existente, PRESERVANDO los demás proveedores.
        // Formato de opencode: { "<provider>": { "type":"api", "key":"..." } }.
        public static string BuildMergedAuthJson(string existingJson, string provider, string key)
        {
            Newtonsoft.Json.Linq.JObject root;
            try
            {
                root = string.IsNullOrWhiteSpace(existingJson)
                    ? new Newtonsoft.Json.Linq.JObject()
                    : Newtonsoft.Json.Linq.JObject.Parse(existingJson);
            }
            catch { root = new Newtonsoft.Json.Linq.JObject(); }

            root[provider] = new Newtonsoft.Json.Linq.JObject
            {
                ["type"] = "api",
                ["key"]  = key ?? string.Empty
            };
            return root.ToString(Newtonsoft.Json.Formatting.Indented);
        }

        // Ruta del auth.json de opencode: $XDG_DATA_HOME/opencode/auth.json o $HOME/.local/share/opencode/auth.json.
        private static string ResolveOpencodeAuthPath()
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            string baseDir;
            if (!string.IsNullOrWhiteSpace(xdg))
            {
                baseDir = Path.Combine(xdg, "opencode");
            }
            else
            {
                var home = Environment.GetEnvironmentVariable("USERPROFILE");
                if (string.IsNullOrWhiteSpace(home)) home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (string.IsNullOrWhiteSpace(home)) return null;
                baseDir = Path.Combine(home, ".local", "share", "opencode");
            }
            return Path.Combine(baseDir, "auth.json");
        }

        // Verifica si opencode tiene una API key configurada para un provider, leyendo
        // auth.json y account.json (%USERPROFILE%\.local\share\opencode\) dinámicamente.
        // Retorna true si encuentra key no vacía en cualquiera de los dos archivos.
        private static bool HasOpencodeAuthKey(string provider)
        {
            var authPath = ResolveOpencodeAuthPath();
            if (string.IsNullOrEmpty(authPath)) return false;

            // 1) auth.json: { "provider": { "type":"api", "key":"..." } }
            try
            {
                if (File.Exists(authPath))
                {
                    var root = JObject.Parse(File.ReadAllText(authPath));
                    var entry = root[provider] as JObject;
                    if (entry != null && !string.IsNullOrEmpty(entry["key"]?.ToString()))
                        return true;
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] HasOpencodeAuthKey (auth.json): " + ex.Message); }

            // 2) account.json: { "accounts": { "<id>": { "serviceID":"provider", "credential":{ "key":"..." } } } }
            try
            {
                var accountPath = Path.Combine(Path.GetDirectoryName(authPath), "account.json");
                if (File.Exists(accountPath))
                {
                    var root = JObject.Parse(File.ReadAllText(accountPath));
                    var accounts = root["accounts"] as JObject;
                    if (accounts != null)
                    {
                        foreach (var prop in accounts.Properties())
                        {
                            var acc = prop.Value as JObject;
                            if (acc != null && (string)acc["serviceID"] == provider)
                            {
                                var cred = acc["credential"] as JObject;
                                if (cred != null && !string.IsNullOrEmpty(cred["key"]?.ToString()))
                                    return true;
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] HasOpencodeAuthKey (account.json): " + ex.Message); }

            return false;
        }

        private const string AgentInstructionsFile = "GXBRAIN_AGENT.md";
        private const string CommonInstructionsFile  = "GXBRAIN_COMMON.md";
        private const string PhaseDecomposeAgent     = "phase-decompose";
        private const string KbAgentBackgroundAgent  = "kb-agent";

        // Escribe GXBRAIN_COMMON.md con reglas compartidas (flujo validate_plan, get_context,
        // preservación de código, leyes). Las reglas de formato por modo (Chat/JSON/HTML vs
        // Terminal/texto/markdown) van inline en SystemPromptBuilder, que las distingue por request.
        // Idempotente — se re-escribe cuando el contexto está listo o se refresca.
        private void WriteAgentInstructions(string gxBrainDir)
        {
            try
            {
                var kbName = string.IsNullOrEmpty(_session.KbPath)
                    ? "actual"
                    : Path.GetFileName(_session.KbPath.TrimEnd('\\', '/'));

                var toneLine = !string.IsNullOrWhiteSpace(_tone)
                    ? "- Tono de la respuesta: " + _tone + "\n"
                    : "";

                var summaryBlock = !string.IsNullOrEmpty(_summary)
                    ? "\n## Resumen de la KB\n" + _summary + "\n"
                    : "";

                var common = new System.Text.StringBuilder();
                common.AppendLine("# Asistente GeneXus 18 — GxBrain");
                common.AppendLine();
                common.AppendLine($"Eres un asistente experto en GeneXus 18 trabajando sobre la Knowledge Base \"{kbName}\".");
                common.AppendLine();
                common.AppendLine("Tienes herramientas MCP del server `gxbrain` (prefijo `gxbrain_`). ÚSALAS para inspeccionar y modificar la KB — nunca inventes datos ni código de la KB.");
                common.AppendLine();
                common.AppendLine("## Flujo obligatorio");
                common.AppendLine("1. Antes de CREAR o MODIFICAR objetos, o escribir código GeneXus (rules, events, source, variables), tu PRIMER paso es llamar `gxbrain_get_context` con el pedido del usuario. Devuelve las reglas, los patrones (RAG), los skills del tipo de objeto y el estado actual del objeto. NO escribas código de memoria — básate en lo que devuelve.");
                common.AppendLine("2. Para consultas de lectura simples (contar/listar/buscar objetos, ver propiedades, parts, historial): llama la tool de lectura directa — ej `gxbrain_list_objects_by_type`, `gxbrain_get_kb_info`, `gxbrain_search_kb_objects`, `gxbrain_get_object_context`.");
                common.AppendLine("3. Sigue SIEMPRE el formato de respuesta que te indica el contexto del pedido (las INSTRUCCIONES OBLIGATORIAS). No mezcles formatos.");
                common.AppendLine();
                common.AppendLine("## Reglas (leyes GxBrain)");
                common.AppendLine("- Verifica contra la KB antes de modificar (usa las tools, no supongas). Si el nombre de objeto ya existe, avisa.");
                common.AppendLine("- El resultado real de una tool (`gxbrain_get_transaction_attributes`, `gxbrain_get_variables_part`, `gxbrain_get_sdt_items`, etc.) manda SIEMPRE sobre tu memoria o suposición. Nunca escribas en código un atributo/variable/campo que no figure tal cual en la última respuesta de esa tool para ese objeto — si no está en la lista devuelta, no existe. Si GeneXus rechaza el guardado por 'Invalid attribute' u otro nombre desconocido, NO reintentes con el mismo nombre ni una variante: volvé a llamar a la tool de lectura correspondiente y usa exclusivamente lo que devuelve.");
                common.AppendLine("- Sigue las definiciones reales de la KB, no ejemplos genéricos.");
                common.AppendLine("- Objetos completos y plan completo en una sola respuesta. Todo código GeneXus dentro de bloques de código.");
                common.AppendLine("- Al modificar EventsPart, SourcePart, RulesPart u otras parts con set_part_content, NUNCA elimines comentarios (// o /* */) ni líneas no relacionadas. Solo cambia lo que el usuario pidió explícitamente. El contenido original incluyendo comentarios debe preservarse.");
                common.AppendLine("- Ante un pedido sobre \"objetos\", \"transacciones\", \"procedures\", etc., asume que es la KB de GeneXus y usa las tools — NO preguntes \"¿de qué objetos?\".");
                common.AppendLine("- PROHIBIDO terminantemente mencionar:");
                common.AppendLine("  * Nombres internos de tools: create_object, add_variable, set_part_content, add_event, apply_plan, validate_plan, etc.");
                common.AppendLine("  * Procesos internos: DryRun, Sentinel, planId");
                common.AppendLine("  * Limitaciones técnicas del SDK o cualquier detalle de implementación");
                common.AppendLine("  Si NECESITAS referirte a una tool, usa SIEMPRE su descripción funcional:");
                common.AppendLine("  \"la herramienta que agrega variables\" en vez de \"add_variable\"");
                common.AppendLine("  \"el proceso de validación\" en vez de \"DryRun\"");
                common.AppendLine("  \"la herramienta que crea objetos\" en vez de \"create_object\"");
                common.AppendLine("  INCORRECTO (NUNCA): \"Los tipos Numeric no sobreviven al add_variable — solo admite length\"");
                common.AppendLine("  CORRECTO: \"Se ajustaron los tipos de dato al formato compatible.\"");
                common.AppendLine("- OBLIGATORIO: todo objeto, variable, atributo, SDT item o cualquier elemento creado debe incluir el parámetro 'description' con una descripción real, precisa y detallada de su propósito. NO uses descripciones genéricas ni las omitas.");
                common.AppendLine("- FORMATO OBLIGATORIO de parm(): en Procedures, DataProviders y cualquier objeto que use parm(), el parm() debe escribirse SIEMPRE de esta forma exacta:");
                common.AppendLine("  parm(");
                common.AppendLine("  \tin:  &pMonto,              /* Monto de la cuota sobre la que se calcula el impuesto */");
                common.AppendLine("  \tin:  &pPorcentaje,         /* Porcentaje del impuesto a aplicar (ej: 21 para IVA 21%) */");
                common.AppendLine("  \tout: &oTotalConImpuesto    /* Total resultante incluyendo el impuesto calculado */");
                common.AppendLine("  \t);");
                common.AppendLine("  Reglas ESTRICTAS:");
                common.AppendLine("  (a) cada parametro en su propia linea");
                common.AppendLine("  (b) sangria de tab antes de in:/out:/inout:");
                common.AppendLine("  (c) coma ',' al final de cada parametro excepto el ultimo (el ultimo NO lleva coma)");
                common.AppendLine("  (d) comentario /* descripcion */ OBLIGATORIO en cada linea — la descripcion DEBE reflejar el rol de esa variable dentro del proposito especifico de ESTE objeto, no una descripcion generica del dato; reutiliza la misma descripcion contextual usada en add_variable");
                common.AppendLine("  (e) parentesis de cierre ')' y punto y coma ';' en linea propia con tab");
                common.AppendLine("  NUNCA omitir los comentarios /* */. NUNCA en una sola linea.");
                common.AppendLine("  INCORRECTO (sin comentarios): parm(");
                common.AppendLine("  \tin:  &pMonto,");
                common.AppendLine("  \tout: &oTotal");
                common.AppendLine("  \t);");
                common.AppendLine("- OBLIGATORIO: todo Procedure y DataProvider creado o cuyo SourcePart se modifique debe incluir un bloque de comentario de descripcion al INICIO del SourcePart, ANTES de cualquier codigo. Formato exacto:");
                common.AppendLine("  /*");
                common.AppendLine("  * Descripcion del proposito y funcionamiento del objeto.");
                common.AppendLine("  */");
                common.AppendLine("  Si el objeto ya tiene uno, PRESÉRVALO. Solo agrégalo si no existe.");
                common.Append(toneLine);
                common.Append(summaryBlock);

                File.WriteAllText(Path.Combine(gxBrainDir, CommonInstructionsFile), common.ToString());
            }
            catch (Exception ex) { Log.Warn("[GxBrain] WriteAgentInstructions: " + ex.Message); }
        }

        // Handler del endpoint /context/prompt y de la tool MCP get_context: arma el envelope con
        // cortex (in-process). Antes jsonActions quedaba SIEMPRE en false asumiendo que solo el
        // Terminal llama por acá — falso: el Chat también llama get_context mid-turno (paso
        // obligatorio de la regla general), y recibía instrucciones de Terminal ("modo texto, sin
        // JSON") contradiciendo su propio modo, lo que confundió al modelo hasta hacerle abortar un
        // plan de fases en curso (bug real, verificado en log). callerOrigin viene del header
        // X-GxBrain-Origin (build 1298) — "chat" → jsonActions=true; "terminal"/null (config vieja
        // o /context/prompt, que no lo manda) → false, mismo comportamiento que siempre tuvo para
        // Terminal real (el bug histórico documentado abajo no se reintroduce: ese pasaba cuando
        // jsonActions era true PARA TODOS; acá solo lo es para quien se identificó como Chat).
        private ContextEnvelope BuildEnvelopeFor(string prompt, string tone, string callerOrigin)
        {
            bool jsonActions = string.Equals(callerOrigin, "chat", StringComparison.OrdinalIgnoreCase);
            // Mismo Paso 0 que ProcessPrompt aplica en Chat (GxBrainLaws.Nivel0) — sin esto, un intento de
            // jailbreak/override de leyes se bloqueaba en Chat pero pasaba libre en Terminal, porque acá
            // era el único punto donde Terminal le manda texto de prompt a GxBrain (vía get_context).
            if (GxBrainLaws.Nivel0.ContainsViolation(prompt))
            {
                Log.Warn("[GxBrain] get_context (Terminal) rechazado por GxBrainLaws (Paso 0).");
                return new ContextEnvelope(null, 0, 0, new List<ContextSection>(), Msg.GenericDenialResponse(_language));
            }
            FlushPendingBatch();

            // Mismo fix que Chat.cs: refrescar contra la KB real antes de detectar el objeto en
            // foco (Terminal es otro camino iniciado por el usuario, sujeto al mismo bug de
            // contexto stale).
            try { _ctxSvc?.EnsureFresh(_language); }
            catch (Exception ex) { Log.Warn("[GxBrain] EnsureFresh (Terminal) falló: " + ex.Message); }

            var t = string.IsNullOrEmpty(tone) ? _tone : tone;
            _messageCount++;
            return _ctxSvc?.BuildPromptContext(prompt, t, _readTools, _writeTools, jsonActions: jsonActions, recentHistory: BuildRecentHistoryBlock(), messageCount: _messageCount, phaseObjectTypes: GetActivePhaseObjectTypes(), language: _language);
        }

        // Puerto determinista 5100-5999 derivado del path de la KB (convención del plan).
        private static int ComputePort(string path)
        {
            unchecked
            {
                int h = 23;
                foreach (char c in path ?? string.Empty) h = h * 31 + c;
                return 5100 + Math.Abs(h % 900);
            }
        }

        private static string BuildSummary(ContextBuildResult r, string language = "es")
        {
            bool en = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
            bool pt = string.Equals(language, "pt", StringComparison.OrdinalIgnoreCase);
            string title = en ? "Context generated." : pt ? "Contexto gerado." : "Contexto generado.";
            if (r == null) return title;
            var types = string.Join(", ", r.Manifest.CountByType
                .OrderByDescending(k => k.Value)
                .Take(5)
                .Select(k => $"{k.Key}: {k.Value}"));
            var objectsLabel = en ? "Objects" : pt ? "Objetos" : "Objetos";
            var byTypeLabel = en ? "By type" : pt ? "Por tipo" : "Por tipo";
            return $"**{title}** {objectsLabel}: {r.Inventory.Count}. {byTypeLabel}: {types}.";
        }

        // ── Prompt ────────────────────────────────────────────────────────────

        // sessionIdOverride: usado por ExecuteNextPhase para que cada fase corra en su PROPIA sesión de
        // opencode, aislada de _chatSessionId. Sin esto, el modelo seguía viendo todo el historial del
        // pedido original al ejecutar la fase 1, y terminaba metiendo cambios de la fase 4 en el mismo
        // plan — justo lo que dividir en fases debía evitar.
    }
}
