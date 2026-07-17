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

        // Listas de tools (derivadas del ToolRegistry) y tono para la "ley".
        private System.Collections.Generic.List<string> _readTools = new System.Collections.Generic.List<string>();
        private System.Collections.Generic.List<string> _writeTools = new System.Collections.Generic.List<string>();
        private string _tone = "";

        // ── Motor LLM del Chat (opencode serve) — solo Chat, no Terminal ──────
        private Mcp.Runner.OpenCodeServeRunner _serveRunner;
        private Mcp.Runner.OpenCodeHttpClient _llmClient;
        private readonly ManualResetEventSlim _engineReady = new ManualResetEventSlim(false);
        private string _model = "";  // override desde SetModel del panel, default vacío (se auto-selecciona free si no hay settings)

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
            public PendingPlanInfo(string summary) { Summary = summary; }
        }
        private readonly object _pendingPlanLock = new object();
        private PendingPlanInfo _pendingPlan;
        private void SetPendingPlan(PendingPlanInfo p) { lock (_pendingPlanLock) { _pendingPlan = p; } }
        private void ClearPendingPlan() { lock (_pendingPlanLock) { _pendingPlan = null; } }
        private PendingPlanInfo GetPendingPlan() { lock (_pendingPlanLock) { return _pendingPlan; } }

        // Planes ya validados/corregidos por validate_plan (Terminal), referenciados por planId en apply_plan.
        private readonly ConcurrentDictionary<string, System.Collections.Generic.List<ToolCallEntry>> _validatedPlans
            = new ConcurrentDictionary<string, System.Collections.Generic.List<ToolCallEntry>>();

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

        // ── Settings del Chat (persisten en la BD via GxBrain_Settings) ──────
        private ISettingsService _settingsSvc;
        private GxBrainSettings _gxSettings;
        private string _toneId = "default";
        private string _language = "es";
        private string _agentModel = "";
        private bool _readonly = true;
        private volatile bool _diffInProgress;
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
