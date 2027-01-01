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
    public partial class GxBrainCoordinator
    {
        public void Start()
        {
            // EnsureSettings ANTES que BuildToolLists: resuelve _recycleBin/_memory desde la
            // connString real, para que la lista de tools que ve el LLM (read/write) ya incluya
            // papelera de reciclaje e historial cuando corresponda (antes quedaban afuera siempre).
            // El login va primero: EnsureSettings y los motores dependen de saber si hay sesión.
            EnsureLoginService();
            EnsureSettings();
            BuildToolLists();
            var baseDir = !string.IsNullOrEmpty(_session.EnvironmentPath) ? _session.EnvironmentPath : _session.KbPath;
            var gxBrainDir = Path.Combine(baseDir, "web", "GxBrain");
            _updates = CreateUpdateService(); // antes del servidor: /update lo usa
            StartHttpServer(gxBrainDir);
            WriteClaudeMcpConfig(gxBrainDir); // MCP gxbrain en web\.mcp.json: Claude Code se conecta solo
            WriteOpenCodeTerminalConfig(gxBrainDir); // MCP gxbrain en web\opencode.json (en segundo plano)
            WriteCodexMcpConfig(gxBrainDir);  // MCP gxbrain en web\.codex\config.toml
            WriteKbSkill(gxBrainDir);         // skill en web\.agents\skills y web\.claude\skills
            WriteKbInstructionFiles(gxBrainDir); // formato GxBrain en web\CLAUDE.md y web\AGENTS.md (bloque propio)
            WriteTerminalLauncher(gxBrainDir);   // web\gxbrain.cmd: gxbrain config / login desde la terminal
            WriteOutputLoadedNotice(gxBrainDir); // aviso "GxBrain cargado" en la ventana Output
            InitAgentEngine(gxBrainDir);
            EnsureContextBuildStarted();
            WirePendingIePanel();
            IsRunning = true;
            _engineReady.Set();
            Log.Info("[GxBrain] Coordinator iniciado.");
            // Filtro de modelos gratis: _llmClient ya existe (InitAgentEngine). Crea el checker (carga la
            // caché de disco, así el filtro aplica ya con datos de sesiones previas) y chequea en background.
            StartFreeModelCheck();
            // Fire-and-forget: nunca debe demorar ni romper el arranque (ver GitHubNoticesChecker,
            // falla silenciosa ante cualquier problema de red/GitHub).
            Task.Run(() => CheckGitHubNoticesAsync());
            Task.Run(() => CheckUpdateAsync()); // versión nueva: línea en Output (GX16 y GX18)
        }

        private async Task CheckGitHubNoticesAsync()
        {
            try
            {
                var checker = new GxBrain.Nexus.Plugin.Notices.GitHubNoticesChecker();
                var notices = await checker.CheckAsync(_gxSettings, s =>
                    _settingsSvc?.SaveWithEnv(_session.KbPath, _session.EnvironmentPath, s));
                foreach (var n in notices)
                    _iePanel?.SendToJs(new { type = "notice", text = n.Text, url = n.Url });
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBrain] CheckGitHubNoticesAsync falló: " + ex.Message);
            }
        }

        private void WirePendingIePanel()
        {
            var p = GxBrain.Nexus.Panel.GxBrainIePanel.Pending;
            if (p == null) return;
            Log.Info("[GxBrain] WirePendingIePanel: (re)conectando panel IE.");
            WireIePanel(p);
            if (p.IsReady) p.OnPanelReady?.Invoke();
        }

        public void WriteMcpPortFile(string kbLocation, string envPath)
        {
            Log.Info($"[GxBrain] WriteMcpPortFile kbLocation='{kbLocation}' envPath='{envPath}'");
            try
            {
                var envDir = Path.IsPathRooted(envPath) ? envPath : Path.Combine(kbLocation, envPath);
                var gxBrainDir = Path.Combine(envDir, "web", "GxBrain");
                Directory.CreateDirectory(gxBrainDir);
                // ResolveMcpPort prueba UNA vez el puerto preferido (hash); si está ocupado (otra KB
                // ya corriendo con el mismo hash), le pide al SO un puerto libre — instantáneo, sin
                // escanear nada. _resolvedMcpPort queda cacheado para que StartHttpServer bindee
                // EXACTAMENTE el mismo puerto que se publica acá. Alcance: solo el puerto del MCP
                // (HttpListener propio de GxBrain) — no toca procesos opencode.exe.
                int port = ResolveMcpPort(gxBrainDir);
                _mcpPortFile = Path.Combine(gxBrainDir, "mcp_port.txt");
                File.WriteAllText(_mcpPortFile, port.ToString());
                Log.Info($"[GxBrain] Puerto MCP {port} escrito en {_mcpPortFile}");
            }
            catch (Exception ex) { Log.Warn("[GxBrain] WriteMcpPortFile: " + ex.Message); }
        }

        private void AccumulateFromResponse(string responseJson)
        {
            try
            {
                var obj = JObject.Parse(responseJson);
                _totalTokensIn += (int)(obj["tokensIn"] ?? 0);
                _totalTokensOut += (int)(obj["tokensOut"] ?? 0);
                _totalCost += (decimal)(obj["costUsd"] ?? 0m);
                SaveStatsForModel(_model);
                if (_totalTokensIn > 0)
                    Log.Info($"[GxBrain] Stats acumulados: tin={_totalTokensIn} tout={_totalTokensOut} cost={_totalCost}");
            }
            catch (Exception ex) { Log.Warn("[GxBrain] AccumulateFromResponse: " + ex.Message); }
        }

        private void LoadStatsForModel(string model)
        {
            if (string.IsNullOrEmpty(model) || _settingsSvc == null) { _totalTokensIn = 0; _totalTokensOut = 0; _totalCost = 0m; return; }
            try
            {
                var repo = _settingsSvc as GxBrain.Memory.SqlServer.SettingsRepository;
                if (repo == null) return;
                var kb = _session.KbPath;
                var env = _session.EnvironmentPath ?? "";
                _totalTokensIn = int.TryParse(repo.ReadStatWithEnv(kb, env, "stin:" + model), out var tin) ? tin : 0;
                _totalTokensOut = int.TryParse(repo.ReadStatWithEnv(kb, env, "stout:" + model), out var tout) ? tout : 0;
                _totalCost = decimal.TryParse(repo.ReadStatWithEnv(kb, env, "stcost:" + model),
                    System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var cost) ? cost : 0m;
            }
            catch (Exception ex) { Log.Warn("[GxBrain] LoadStatsForModel: " + ex.Message); }
        }

        private void SaveStatsForModel(string model)
        {
            if (string.IsNullOrEmpty(model) || _settingsSvc == null) return;
            try
            {
                var repo = _settingsSvc as GxBrain.Memory.SqlServer.SettingsRepository;
                if (repo == null) return;
                var kb = _session.KbPath;
                var env = _session.EnvironmentPath ?? "";
                repo.SaveStatWithEnv(kb, env, "stin:" + model, _totalTokensIn.ToString());
                repo.SaveStatWithEnv(kb, env, "stout:" + model, _totalTokensOut.ToString());
                repo.SaveStatWithEnv(kb, env, "stcost:" + model, _totalCost.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception ex) { Log.Warn("[GxBrain] SaveStatsForModel: " + ex.Message); }
        }

        private void SendStatsToIe()
        {
            _iePanel?.SendToJs(new { type = "updateStats", tin = _totalTokensIn, tout = _totalTokensOut, cost = _totalCost });
        }

        public void Stop()
        {
            IsRunning = false;
            _engineReady.Reset();
            StopFreeModelCheck();
            try { DisposeAgentEngine(); } catch (Exception ex) { Log.Warn("[GxBrain] Stop agents: " + ex.Message); }
            try { _ctxTimer?.Dispose(); _ctxTimer = null; } catch (Exception ex) { Log.Warn("[GxBrain] Stop timer: " + ex.Message); }
            try { _mcpServer?.Stop(); _mcpServer = null; } catch (Exception ex) { Log.Warn("[GxBrain] Stop mcp: " + ex.Message); }
            try { _llmClient?.Dispose(); _llmClient = null; } catch (Exception ex) { Log.Warn("[GxBrain] Stop llm: " + ex.Message); }
            try { _serveRunner?.Dispose(); _serveRunner = null; } catch (Exception ex) { Log.Warn("[GxBrain] Stop serve: " + ex.Message); }
            try { _agentLlmClient?.Dispose(); _agentLlmClient = null; } catch (Exception ex) { Log.Warn("[GxBrain] Stop llm agentes: " + ex.Message); }
            try { _agentServeRunner?.Dispose(); _agentServeRunner = null; } catch (Exception ex) { Log.Warn("[GxBrain] Stop serve agentes: " + ex.Message); }
            try { _sentinelLlmClient?.Dispose(); _sentinelLlmClient = null; } catch (Exception ex) { Log.Warn("[GxBrain] Stop llm sentinel: " + ex.Message); }
            try { _sentinelServeRunner?.Dispose(); _sentinelServeRunner = null; } catch (Exception ex) { Log.Warn("[GxBrain] Stop serve sentinel: " + ex.Message); }
            if (!string.IsNullOrEmpty(_mcpPortFile) && File.Exists(_mcpPortFile))
            {
                try { File.Delete(_mcpPortFile); Log.Info("[GxBrain] mcp_port.txt borrado."); } catch (Exception ex) { Log.Warn("[GxBrain] No se pudo borrar mcp_port.txt: " + ex.Message); }
            }
            Log.Info("[GxBrain] Coordinator detenido.");
        }

        public void Dispose()
        {
            Stop();
            // Detiene la validación periódica de la sesión de GitHub (timer de 30 min) y un login en curso.
            try { (_login as IDisposable)?.Dispose(); } catch (Exception ex) { Log.Warn("[GxBrain] Dispose login: " + ex.Message); }
        }
    }
}
