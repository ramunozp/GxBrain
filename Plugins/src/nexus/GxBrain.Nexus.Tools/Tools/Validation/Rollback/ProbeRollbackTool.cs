using System;
using System.Collections.Generic;
using System.IO;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>
    /// TOOL INTERNA de diagnóstico: aplica un plan dentro de una transacción, lo deshace siempre y compara la
    /// KB antes y después. Solo corre en una KB que tenga el archivo de permiso.
    /// </summary>
    public class ProbeRollbackTool : KbToolBase
    {
        public const string ToolName = "probe_rollback";
        public const string PermissionFile = "permitir-prueba-deshacer.txt";

        private readonly Func<string, IKbTool> _find;
        private readonly Func<Func<ToolResult>, ToolResult> _onUiThread;

        private readonly Func<SessionContext, IList<ToolCallEntry>, Func<string>, ExecuteResult> _execute;
        private readonly ProbeBatchJob _job = new ProbeBatchJob();

        /// <param name="find">Resuelve las tools de las acciones por nombre.</param>
        /// <param name="execute">Aplica un plan con el motor de apply_plan.</param>
        /// <param name="onUiThread">Ejecuta el bloque entero en el hilo de la interfaz.</param>
        public ProbeRollbackTool(Func<string, IKbTool> find, Func<Func<ToolResult>, ToolResult> onUiThread,
            Func<SessionContext, IList<ToolCallEntry>, Func<string>, ExecuteResult> execute)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _find = find ?? throw new ArgumentNullException(nameof(find));
            _onUiThread = onUiThread ?? throw new ArgumentNullException(nameof(onUiThread));
        }

        public override string Name => ToolName;
        public override bool RequiresDiffApproval => false;
        public override string Description => "INTERNA. Aplica un plan en una transacción, la deshace y compara la KB.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("actions", "array", "Acciones, mismo formato que validate_plan. Vacío = solo dos fotos."),
            Optional("stopAfter", "integer", "Aplicar solo las primeras N acciones.", -1),
            Optional("throwAfter", "integer", "Lanzar una excepción tras N acciones.", -1),
            Optional("repeat", "integer", "Repetir el ciclo aplicar/deshacer.", 1),
            Optional("casesFile", "string", "Modo por lote: nombre de un archivo de casos dentro de web/GxBrain.", null),
            Optional("blockSize", "integer", "Casos por foto completa en el modo por lote.", 50),
            Optional("stop", "boolean", "Corta el lote en curso.", false));

        public static string PermissionPath(SessionContext session)
        {
            var baseDir = !string.IsNullOrEmpty(session.EnvironmentPath) ? session.EnvironmentPath : session.KbPath;
            return string.IsNullOrEmpty(baseDir) ? null : Path.Combine(baseDir, "web", "GxBrain", PermissionFile);
        }

        protected override ToolResult ExecuteCore(SessionContext session, IReadOnlyDictionary<string, object> parameters)
        {
            var permission = PermissionPath(session);
            if (permission == null || !File.Exists(permission))
                return ToolResult.Fail($"probe_rollback no está permitida en esta KB: falta el archivo web/GxBrain/{PermissionFile}.");

            if (GetBool(parameters, "stop", false))
            {
                _job.Stop();
                return ToolResult.Ok(new { stopping = true });
            }
            var casesFile = GetString(parameters, "casesFile");
            if (!string.IsNullOrWhiteSpace(casesFile))
                return StartBatch(session, Path.Combine(Path.GetDirectoryName(permission), Path.GetFileName(casesFile)),
                    GetInt(parameters, "blockSize", 50));

            List<ToolCallEntry> actions;
            try { actions = ParseActions(parameters); }
            catch (Exception ex)
            {
                Log.Warn($"[probe_rollback] 'actions' inválido: {ex.Message}");
                return ToolResult.Fail("'actions' no es un array JSON de acciones: " + ex.Message);
            }

            var warnings = new List<string>();
            var rejected = ProbeActionPolicy.Prepare(actions, _find, warnings);
            if (rejected != null) return ToolResult.Fail(rejected);

            var options = new ProbeOptions
            {
                StopAfter = GetInt(parameters, "stopAfter", -1),
                ThrowAfter = GetInt(parameters, "throwAfter", -1),
                Repeat = Math.Min(50, Math.Max(1, GetInt(parameters, "repeat", 1)))
            };
            return _onUiThread(() => Probe(session, actions, options, warnings));
        }

        private ToolResult StartBatch(SessionContext session, string path, int blockSize)
        {
            if (!File.Exists(path)) return ToolResult.Fail($"No existe el archivo de casos '{path}'.");
            var results = ProbeBatchJob.ResultsPath(path);
            List<ProbeCase> cases;
            try { cases = ProbeBatchJob.Pending(File.ReadAllText(path), File.Exists(results) ? File.ReadAllLines(results) : new string[0]); }
            catch (Exception ex)
            {
                Log.Warn($"[probe_rollback] Archivo de casos inválido: {ex.Message}");
                return ToolResult.Fail("Archivo de casos inválido: " + ex.Message);
            }

            var warnings = new List<string>();
            foreach (var item in cases)
            {
                var rejected = ProbeActionPolicy.Prepare(item.Acciones, _find, warnings);
                if (rejected != null) return ToolResult.Fail($"Caso '{item.Id}': {rejected}");
            }

            IRollbackHost host = null;
            var ready = _onUiThread(() =>
            {
                var kb = UIServices.KB?.CurrentKB;
                if (kb == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");
                host = new SdkRollbackHost(kb, session, _execute);
                return ToolResult.Ok(null);
            });
            if (!ready.Success) return ready;

            Action<Action> step = work =>
            {
                var done = _onUiThread(() => { work(); return ToolResult.Ok(null); });
                if (!done.Success) throw new InvalidOperationException(done.Error);
            };
            if (!_job.Start(path, cases, blockSize, host, step)) return ToolResult.Fail("Ya hay un lote corriendo.");
            return ToolResult.Ok(new { started = true, cases = cases.Count, results, warnings });
        }

        private ToolResult Probe(SessionContext session, List<ToolCallEntry> actions, ProbeOptions options, List<string> warnings)
        {
            var kb = UIServices.KB?.CurrentKB;
            if (kb == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");
            var report = RollbackRunner.Run(new SdkRollbackHost(kb, session, _execute), actions, options);
            report.Warnings.AddRange(warnings);
            report.Warnings.Add("Árbol del explorador: no se compara (sin API de lectura verificada).");
            report.Warnings.Add("Escrituras por otra conexión: se detectan solo si llegan a la base de la KB o a archivos de su carpeta; " +
                                "la base de GxBrain y las rutas externas no se comparan.");
            return ToolResult.Ok(report);
        }

        private static List<ToolCallEntry> ParseActions(IReadOnlyDictionary<string, object> parameters)
        {
            if (!parameters.TryGetValue("actions", out var raw) || raw == null) return new List<ToolCallEntry>();
            var token = raw as JToken;
            if (token == null)
            {
                var text = raw as string ?? JsonConvert.SerializeObject(raw);
                if (string.IsNullOrWhiteSpace(text)) return new List<ToolCallEntry>();
                token = JToken.Parse(text);
            }
            else if (token.Type == JTokenType.String) token = JToken.Parse((string)token);
            return token.ToObject<List<ToolCallEntry>>() ?? new List<ToolCallEntry>();
        }
    }
}
