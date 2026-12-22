using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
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
    public partial class GxBrainCoordinator : IDisposable, IContextProgress
    {
        private static readonly GxLogger Log = GxLogger.For<GxBrainCoordinator>();

        private readonly SessionContext _session;

        public bool IsRunning { get; private set; }

        public bool IsEngineReady => _engineReady.IsSet;

        // ── Contexto de la KB (cortex) ────────────────────────────────────────
        private ContextService _ctxSvc;
        private McpHttpServer _mcpServer;
        private Timer _ctxTimer;
        private GxBrainIePanel _iePanel;
        private volatile bool _ctxStarted;
        private volatile bool _contextReady;
        private string _summary;
        private string _lastDetail = "Preparando el contexto de la KB…";
        private readonly int _refreshHours = 1;   // KnowledgeTtlHours (default 1h)
        private string _mcpPortFile;
        // Puerto MCP realmente bindeado (no el "preferido" por hash) — resuelto una vez en
        // WriteMcpPortFile y reutilizado por StartHttpServer para que ambos coincidan siempre.
        // Ver ResolveMcpPort en GxBrainCoordinator.OpenCode.cs. Alcance acotado a ESTE puerto
        // únicamente — no toca los procesos opencode.exe ni sus puertos/config.
        private int _resolvedMcpPort;

        // Listas de tools (derivadas del ToolRegistry) y tono para la "ley".
        private System.Collections.Generic.List<string> _readTools = new System.Collections.Generic.List<string>();
        private System.Collections.Generic.List<string> _writeTools = new System.Collections.Generic.List<string>();
        private string _tone = "";

        // ── Motor LLM del Chat (opencode serve) — solo Chat, no Terminal ──────
        private Mcp.Runner.OpenCodeServeRunner _serveRunner;
        private Mcp.Runner.OpenCodeHttpClient _llmClient;
        private readonly ManualResetEventSlim _engineReady = new ManualResetEventSlim(false);
        private string _model = "";  // override desde SetModel del panel, default vacío (se auto-selecciona free si no hay settings)

        // ── Motor LLM de los Agentes autónomos (opencode serve DEDICADO, D1/C1) ──────────────────
        // Segundo proceso 'opencode serve' + su cliente HTTP, exclusivos para el camino de agentes
        // autónomos de KB — puerto propio (banda 6100-6999, ComputeAgentServePort), distinto del
        // Chat (4100-4999) y del MCP (5100-5999). Apunta al MISMO opencode.json / MISMO MCP
        // (5100+hash) que el Chat, difiere solo en --port. Objetivo: que un agente en un ciclo largo
        // de Sentinel nunca compita por el mismo proceso HTTP que el chat interactivo del usuario, y
        // viceversa (causa raíz 1, ver 03_arquitecto_specs.json de esta corrida).
        private Mcp.Runner.OpenCodeServeRunner _agentServeRunner;
        private Mcp.Runner.OpenCodeHttpClient _agentLlmClient;

        // ── Motor LLM del Sentinel (opencode serve DEDICADO) ────────────────────────────
        // Tercer proceso 'opencode serve' + su cliente HTTP, exclusivos para el Sentinel de
        // corrección de validate_plan — banda 7100-7999 para no colisionar con Chat (4100),
        // Agentes (6100) ni MCP (5100). El Sentinel corrige planes tanto del Chat como de
        // agentes autónomos: sin serve propio, competía por el proceso HTTP del Chat y se
        // colgaba cuando otros agentes/chat/tasks saturaban el puerto compartido.
        private Mcp.Runner.OpenCodeServeRunner _sentinelServeRunner;
        private Mcp.Runner.OpenCodeHttpClient _sentinelLlmClient;

        // true mientras _llmClient.Run() está en vuelo (Chat esperando la respuesta de su propio motor).
        // Un write tool / apply_plan / diff que llegue por MCP mientras esto es false vino de Terminal
        // (el LLM externo del usuario), no del motor embebido — no debe postear nada al panel de Chat.
        private volatile bool _chatTurnActive;

        // ── Pipeline de escritura (DryRun → Sentinel → Execute → Rollback) ────
        private GxToolsWrapper _toolsWrapper;
        private ExecutionEngine _execEngine;
        private DryRunEngine _dryRun;
        private DiffBuilder _diffBuilder;
        private SentinelSvc _sentinel;

        // ── Multi-fase (Phase Orchestration) ─────────────────────────────────
        private readonly RollbackManager _phaseRollback = new RollbackManager();
        private PhaseOrchestrator _phaseOrch;

        // Plan (normal o de fases) mostrado en el chat y todavía sin aprobar/cancelar. Local a esta
        // instancia del coordinator — se pierde si se cierra GeneXus, adrede: un plan viejo puede quedar
        // basado en un estado de la KB que ya cambió, y no queremos reaplicarlo a ciegas al reabrir.
        private sealed class PendingPlanInfo
        {
            public string Summary { get; }
            public DateTime CreatedAt { get; } = DateTime.Now;
            // Objetos afectados por este plan (formato "objType::objName", vía AgentKeyOf) — fuente
            // del bloqueo por objeto (C4): un agente autónomo consulta esta lista antes de correr
            // sobre un objeto que todavía tiene un plan de chat pendiente de aprobar/rechazar.
            public IReadOnlyList<string> AffectedObjectKeys { get; }
            public PendingPlanInfo(string summary, IReadOnlyList<string> affectedObjectKeys = null)
            {
                Summary = summary;
                AffectedObjectKeys = affectedObjectKeys ?? new List<string>();
            }
        }
        private readonly object _pendingPlanLock = new object();
        private PendingPlanInfo _pendingPlan;
        private void SetPendingPlan(PendingPlanInfo p) { lock (_pendingPlanLock) { _pendingPlan = p; } }
        private void ClearPendingPlan() { lock (_pendingPlanLock) { _pendingPlan = null; _pendingRealDependencyCommits = null; } }
        private PendingPlanInfo GetPendingPlan() { lock (_pendingPlanLock) { return _pendingPlan; } }

        // Bloqueo por objeto (D2/C4): true si 'objType:objName' está comprometido por CUALQUIERA de
        // las fuentes de un plan activo — un agente autónomo NO debe correr sobre un objeto en este
        // estado (se pospone, ver DeferAgentRun en GxBrainCoordinator.Agents.cs). Comparaciones
        // OrdinalIgnoreCase, consistentes con AgentKeyOf/objKey ya usados en el resto del coordinator.
        private bool IsObjectLockedByActivePlan(string objType, string objName)
        {
            if (string.IsNullOrWhiteSpace(objName)) return false;
            var key = AgentKeyOf(objType, objName);

            // (a) Plan de fases en ejecución: el objeto está entre los de CUALQUIER fase del plan (no
            // solo la fase actual) — fix 2026-07-24: antes solo miraba currentPhase.ObjectNames, y como
            // TryAdvancePhaseAfterApply avanza la fase actual casi al mismo tiempo que se dispara un
            // agente en segundo plano (fire-and-forget), el objeto de la fase recién aplicada dejaba de
            // figurar como bloqueado apenas se avanzaba a la fase siguiente, aunque el plan completo
            // siguiera activo. Con AllObjectNames (unión de todas las fases), el objeto sigue bloqueado
            // hasta que el plan completo termine (IsActive == false), sin importar en qué fase esté.
            if (_phaseOrch != null && _phaseOrch.IsActive
                && _phaseOrch.AllObjectNames.Any(n => string.Equals(n, objName, StringComparison.OrdinalIgnoreCase)))
                return true;

            // (b) Plan pendiente de confirmar (tarjeta Confirmar/Cancelar mostrada en el chat).
            var pending = GetPendingPlan();
            if (pending?.AffectedObjectKeys != null
                && pending.AffectedObjectKeys.Any(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)))
                return true;

            // (c) Plan validado por Terminal (validate_plan) sin aplicar todavía (apply_plan).
            if (_validatedPlans != null)
            {
                foreach (var kv in _validatedPlans)
                {
                    if (kv.Value == null) continue;
                    if (kv.Value.Any(a => a?.Parameters != null
                        && a.Parameters.TryGetValue("objectName", out var on) && on != null
                        && string.Equals(on.ToString(), objName, StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
            }

            // (d) Batch de escritura en curso del chat sobre ese objeto (_pendingBatch usa clave "objType:objName").
            var batchKey = (objType ?? "?") + ":" + (objName ?? "?");
            if (_pendingBatch != null && _pendingBatch.ContainsKey(batchKey))
                return true;

            return false;
        }

        // Pedido explícito del usuario (2026-07-19): dependencias reales (atributos nuevos sobre un
        // objeto YA EXISTENTE) que la ÚLTIMA validación exitosa comprometió contra la KB real ANTES de
        // que el usuario apruebe el plan (ver DryRunEngine.TryValidateAndCommitRealDependency /
        // DryRunResult.RealDependencyCommits) — objectName -> nombres de atributo creados. Si el usuario
        // RECHAZA la tarjeta (o abandona el plan con un prompt nuevo sin actuar), hay que revertirlos —
        // ver RollbackPendingRealDependencyCommits (GxBrainCoordinator.Phases.cs). Si el usuario APRUEBA,
        // simplemente se limpia (ClearPendingPlan) sin revertir: la dependencia ya es parte legítima del
        // plan aplicado.
        private System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> _pendingRealDependencyCommits;

        // Resultado de la ÚLTIMA llamada a ValidateAndCorrect (ver GxBrainCoordinator.UiDispatch.cs) —
        // única forma de leer 'RealDependencyCommits' sin cambiar la firma del método (usado por 6+
        // call sites ya existentes, todos desestructurando una tupla de 3). Llamada síncrona, un solo
        // hilo a la vez por turno — seguro leerlo inmediatamente después de cada llamada.
        private DryRunResult _lastValidateAndCorrectDryRun;

        // Planes ya validados/corregidos por validate_plan (Terminal), referenciados por planId en apply_plan.
        private readonly ConcurrentDictionary<string, System.Collections.Generic.List<ToolCallEntry>> _validatedPlans
            = new ConcurrentDictionary<string, System.Collections.Generic.List<ToolCallEntry>>();

        // planIds de _validatedPlans que validó el chat del panel (X-GxBrain-Origin: chat). Un mensaje
        // nuevo del chat expira solo estos; los de clientes externos (Terminal, Claude Code) se conservan.
        // Bug real: un mensaje en el chat borraba el planId recién validado por un cliente externo y su
        // apply_plan respondía "No hay plan para aplicar".
        private readonly ConcurrentDictionary<string, byte> _chatPlanIds = new ConcurrentDictionary<string, byte>();

        // Registro de acciones del plan activo: qué objetos fueron creados o modificados en este plan.
        // key = "Transaction:TarjetaCliente", value = "create" | "modify".
        // Se puebla en HandleApprove al ejecutar acciones. Se consume en RunAgentCore para que los
        // agentes on_create sepan si el objeto es nuevo (aunque ya exista físicamente en la KB).
        // Se limpia recién cuando TERMINÓ EL ÚLTIMO agente de la tanda disparada para ese objeto
        // (ver _pendingPlanStateConsumers) — no al terminar cada agente individual. Bug real
        // (2026-07-28): con dos agentes sobre el mismo objeto (agrega-tenant + sentinel-chile,
        // ambos OnCreate, serializados por el semáforo por objeto), el primero en terminar borraba
        // la entrada antes de que el segundo la leyera — perdía la marca de "es nuevo" y concluía
        // erróneamente que el objeto ya existía de antes.
        internal readonly ConcurrentDictionary<string, string> PlanObjectActions =
            new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // objKey → cantidad de agentes de la tanda actual que todavía no terminaron de consultar
        // PlanObjectActions para ese objeto. Cuando llega a 0, esa es la "mini tarea" que limpia
        // la entrada de PlanObjectActions — nunca el propio agente que termina, para no pisar a
        // los demás agentes de la misma tanda que siguen esperando su turno (semáforo por objeto).
        private readonly ConcurrentDictionary<string, int> _pendingPlanStateConsumers =
            new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Plan de fases propuesto por Terminal (propose_phases), pendiente de confirmar con confirm_phases.
        // Separado de _validatedPlans a propósito: ese diccionario lo limpia cada turno de Chat
        // (ProcessPrompt) y este no debe perderse por eso — vive fuera del ciclo de vida de un turno.
        private readonly ConcurrentDictionary<string, System.Collections.Generic.List<PhaseDefinition>> _proposedPhasePlans
            = new ConcurrentDictionary<string, System.Collections.Generic.List<PhaseDefinition>>();

        // Red de seguridad: el LLM del Chat puede llamar propose_phases (tool MCP, pensada
        // originalmente para Terminal) en vez de disparar la tarjeta con botones del panel. Esa
        // tool solo devuelve TEXTO — sin esto, la aprobación queda librada a que el modelo
        // interprete bien un "sí" suelto y llame confirm_phases por su cuenta, lo cual no es
        // confiable (visto en producción: 2 "sí" seguidos sin ningún efecto). Si durante el turno
        // se propuso un plan con origin=chat, se lo adjunta como phasePlanJson real al final —
        // mismo mecanismo y mismo botón que ya funciona para la detección automática de fases.
        // Se resetea al inicio de cada ProcessPrompt (igual que _validatedPlans).
        private System.Collections.Generic.List<PhaseDefinition> _pendingChatPhasePlan;

        // ── Historial + caché del Chat (persisten en la BD) ──────────────────
        private IMemoryService _memory;       // gb.GxBrain_PromptHistory
        private ICacheService _cache;         // gb.GxBrain_Cache (respuestas)
        private IRecycleBinRepository _recycleBin; // gb.GxBrain_RecycleBin
        private string _chatSessionId;        // sesión persistente por KB (continúa al reabrir)
        private int _messageCount;            // contador de mensajes en la sesión (1-based), para recordatorio cada 10
        private bool _historySentToIe;        // evita doble envío de initHistory
        // Pedido explícito del usuario (2026-07-29): los agentes automáticos (on_open/on_create/
        // on_modify) NO deben disparar hasta que el usuario haga clic en "Iniciar chat" en el panel
        // — antes solo estaba bloqueada la parte VISUAL (tarjetas/footer, ver IeChatHtmlBuilder
        // _chatStarted), pero el motor de agentes seguía corriendo de verdad por atrás (llamando al
        // LLM y hasta aplicando cambios si commented:false) desde que arrancaba el coordinator,
        // sin relación con esta bandera. false hasta que llega el mensaje JS "chatStarted".
        private bool _chatStartedForAgents;

        // ── Settings del Chat (persisten en la BD via GxBrain_Settings) ──────
        private ISettingsService _settingsSvc;
        private GxBrainSettings _gxSettings;
        private string _toneId = "default";
        private string _language = "es";
        private string _agentModel = "";
        // Nivel de razonamiento del agente "build" — combo al lado del selector de modelo principal
        // en el panel (ver IeChatHtmlBuilder). Se manda al armar opencode.json (EnsureOpencodeConfig).
        private string _reasoningEffort = "medium";
        private bool _readonly = true;
        // Migrado de 'volatile bool' a exclusión atómica (mismo patrón que _batchFlushInProgress, D3/C5
        // de esta corrida — regla del proyecto: mismo fix en todo el patrón). ShowDiffBlocking hacía
        // "if (_diffInProgress) return Fail; ... _diffInProgress = true;" como dos pasos separados —
        // check-then-act no atómico: dos hilos podían leer 'false' a la vez y ambos abrir ventana de
        // diff. 0 = libre, 1 = ocupado, manipulado con Interlocked.CompareExchange/Exchange.
        private int _diffInProgress;
        // /autoaccept (parseado en ProcessPrompt, igual patrón que /nocache): mientras esté en true,
        // los planes propuestos (chat y de fase) se auto-aprueban solos, y ShowDiffBlocking salta la
        // ventana de diff y aplica directo — sin esperar ningún click. Queda prendido durante TODA la
        // tarea actual (incluye las fases sucesivas de un plan de fases) y se apaga solo cuando
        // TryAdvancePhaseAfterApply detecta que no queda ninguna fase más pendiente (o, si nunca hubo
        // fases, apenas se aplica el único plan). Pedido explícito del usuario (2026-07-19): auto-
        // aprobar TODO, incluida la ventana de diff sobre objetos existentes, pero solo por la duración
        // de la tarea puntual — no un modo persistente de la sesión completa.
        private volatile bool _autoAcceptActive;
        // Estado del wizard de creación de agente (/agent new sin descripción). Null = wizard inactivo.
        // Cada paso pregunta al usuario y espera su respuesta en el siguiente mensaje del chat.
        // Si el usuario escribe cualquier otro comando (/, en cualquier parte), el wizard se cancela.
        private AgentWizardState _agentWizard;
        private sealed class AgentWizardState
        {
            public int Step; // 1=name, 2=scope, 3=triggers, 4=objectTypes, 5=depends_on, 6=commented, 7=description, 8=done
            public string Name;
            public string Scope; // "global" o "kb"
            public List<string> Triggers = new List<string>();
            public List<string> ObjectTypes = new List<string>();
            public List<string> DependsOn = new List<string>();
            public bool Commented = true;
            public string Description;
        }

        // Estado del selector de agente manual (/agent run sin nombre). Null = selector inactivo.
        // Muestra una tabla numerada solo con agentes manuales y espera que el usuario ingrese
        // el número del agente a ejecutar. Si el usuario escribe cualquier comando con /, se cancela.
        private AgentRunPickerState _agentRunPicker;
        private sealed class AgentRunPickerState
        {
            public List<AgentDefinition> Agents;
            public string Scope;
        }

        internal static string LanguageDirective(string language)
        {
            if (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase))
                return "!! RESPONSE LANGUAGE: write ALL output (explanations, instructions, descriptions, phase descriptions, agent definitions) COMPLETELY IN ENGLISH. This rule has absolute priority over any other language cue. NEVER translate GeneXus object/attribute/variable/table NAMES — keep them exactly as they are. !!";
            if (string.Equals(language, "pt", StringComparison.OrdinalIgnoreCase))
                return "!! IDIOMA DE RESPOSTA: escreva TUDO (explicações, instruções, descrições, descrições de fase, definições de agente) COMPLETAMENTE EM PORTUGUÊS. Esta regra tem prioridade absoluta sobre qualquer outro sinal de idioma. NUNCA traduza NOMES de objetos/atributos/variáveis/tabelas GeneXus — mantenha-os exatamente como estão. !!";
            return "!! IDIOMA DE RESPUESTA: escribe TODO (explicaciones, instrucciones, descripciones, descripciones de fase, definiciones de agente) COMPLETAMENTE EN ESPAÑOL NEUTRO. Esta regla tiene prioridad absoluta sobre cualquier otra señal de idioma. NUNCA traduzcas NOMBRES de objetos/atributos/variables/tablas GeneXus — déjalos exactamente como están. !!";
        }

        private GxBrain.Nexus.Panel.GxBrainDiffPanel _currentDiffPanel;
        private string _gxBrainDirCache;
        private int _totalTokensIn;
        private int _totalTokensOut;
        private decimal _totalCost;
        private readonly Random _thinkingRand = new Random();

        // ── Batch de escrituras (acumula tools individuales en un solo diff+save) ─
        private readonly ConcurrentDictionary<string, System.Collections.Generic.List<ToolCallEntry>> _pendingBatch
            = new ConcurrentDictionary<string, System.Collections.Generic.List<ToolCallEntry>>();

        public GxBrainCoordinator(SessionContext session, object memory = null)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _memory  = memory as IMemoryService;
        }
    }
}
