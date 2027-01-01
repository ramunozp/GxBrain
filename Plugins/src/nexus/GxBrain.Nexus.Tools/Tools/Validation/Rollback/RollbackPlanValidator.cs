using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>
    /// Valida un plan aplicándolo dentro de una transacción que se deshace SIEMPRE. Devuelve la misma forma que
    /// la validación con temporales. Una instancia por sesión: si la KB no vuelve a estar igual, queda apagada.
    /// </summary>
    public sealed class RollbackPlanValidator
    {
        private static readonly GxLogger Log = GxLogger.For<RollbackPlanValidator>();
        private static readonly Regex Identifier = new Regex(@"[\p{L}_][\p{L}\p{Nd}_]*");
        private const string FailedSuffix = " | No se pudo deshacer: ";

        private readonly Func<string, IKbTool> _find;

        public RollbackPlanValidator(Func<string, IKbTool> find)
        {
            _find = find ?? throw new ArgumentNullException(nameof(find));
        }

        /// <summary>true tras una comprobación fallida: no se vuelve a usar en la sesión.</summary>
        public bool Disabled { get; private set; }

        private sealed class Segment
        {
            public string Name;
            public List<ToolCallEntry> Actions = new List<ToolCallEntry>();
        }

        /// <summary>
        /// null = este plan (o esta sesión) sigue por la validación con temporales.
        /// </summary>
        /// <exception cref="ValidationBlockedException">Ahora no se puede validar.</exception>
        public DryRunResult Validate(IValidationHost host, IList<ToolCallEntry> actions, bool readOnly,
            CancellationToken cancellationToken, Action<int, int, string> progress = null)
        {
            // Con solo lectura no se escribe nada, ni deshaciendo: tampoco temporales.
            if (readOnly) throw new ValidationBlockedException("Solo lectura activado: el plan no se valida aplicándolo.");
            if (Disabled || actions == null || actions.Count == 0) return null;

            var copy = actions.Select(Copy).ToList();
            var rejected = ProbeActionPolicy.Prepare(copy, _find, new List<string>());
            var warnings = new List<string>();
            ProbeActionPolicy.Prepare(actions.Select(Copy).ToList(), _find, warnings);
            if (rejected != null || warnings.Count > 0)
            {
                Log.Info($"[validacion-deshacer] El plan va por temporales: {rejected ?? warnings[0]}");
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var watch = Stopwatch.StartNew();
            var names = TouchedNames(copy);
            int depth = host.Depth;
            if (depth != 0)
                throw new ValidationBlockedException(depth < 0
                    ? "No se pudo contar las transacciones abiertas: no se valida. Intenta de nuevo."
                    : "Ya hay una transacción abierta en la KB: espera a que termine y vuelve a validar.");
            var specifying = host.IsSpecifying;
            if (specifying == null)
            {
                Log.Warn("[validacion-deshacer] No se sabe si hay una especificación en curso: se usan temporales.");
                return null;
            }
            if (specifying.Value)
                throw new ValidationBlockedException("Hay una especificación en curso: espera a que termine y vuelve a validar.");
            var unsaved = host.UnsavedTabs(names);
            if (unsaved.Count > 0)
                throw new ValidationBlockedException("Hay pestañas con cambios sin guardar de objetos del plan: " +
                    string.Join(", ", unsaved.Distinct()) + ". Guarda (o descarta) los cambios y vuelve a validar.");

            var before = host.Stamps(names);
            long checkMs = watch.ElapsedMilliseconds;

            var result = new DryRunResult { DryRunNivel = "fuerte" };
            Exception failure = null;
            // Lee el estado previo antes de abrir la transacción.
            var review = host is IReviewHost reader ? new PlanReview(reader, copy) : null;
            watch.Restart();
            try
            {
                host.Begin();
                Apply(host, Segments(copy), result, cancellationToken, progress);
                // Aplicado entero y todavía sin deshacer: objetos tocados y quienes los usan.
                if (result.Errores.Count == 0 && review != null)
                {
                    progress?.Invoke(copy.Count, copy.Count, "Revisión final.");
                    review.Run(cancellationToken);
                }
            }
            catch (Exception ex)
            {
                if (!(ex is OperationCanceledException)) Log.Error("[validacion-deshacer] Falló la validación.", ex);
                failure = ex;
            }
            long applyMs = watch.ElapsedMilliseconds;

            watch.Restart();
            string broken = null;
            try { host.RollbackTo(0); }
            catch (Exception ex)
            {
                Log.Error("[validacion-deshacer] Falló el deshacer.", ex);
                broken = "falló el deshacer: " + ex.Message;
            }
            long rollbackMs = watch.ElapsedMilliseconds;

            watch.Restart();
            try
            {
                host.Cleanup();
                if (broken == null && failure == null && review != null) AddReview(review, result);
                broken = broken ?? Differences(host, names, before);
            }
            catch (Exception ex)
            {
                Log.Error("[validacion-deshacer] No se pudo limpiar o comprobar tras deshacer.", ex);
                broken = broken ?? "no se pudo limpiar ni comprobar: " + ex.Message;
            }
            Log.Info($"[GxBrain/Perf] validacion-deshacer: comprobación previa={checkMs}ms, aplicar={applyMs}ms, " +
                     $"deshacer={rollbackMs}ms, limpiar y comprobar={watch.ElapsedMilliseconds}ms.");

            if (broken != null)
            {
                Disabled = true;
                var message = "La KB no quedó como antes de validar (" + broken + "). Revisa la KB antes de seguir; " +
                              "la validación con deshacer queda apagada en esta sesión.";
                Log.Error("[validacion-deshacer] " + message);
                throw new ValidationBlockedException(message);
            }
            if (failure is OperationCanceledException) throw new OperationCanceledException(cancellationToken);
            if (failure is ValidationBlockedException) throw failure;
            if (failure != null) throw new ValidationBlockedException("No se pudo validar el plan: " + failure.Message);

            result.Executable = result.Errores.Count == 0;
            return result;
        }

        private static void AddReview(PlanReview review, DryRunResult result)
        {
            foreach (var error in review.Finish(result.Avisos))
            {
                result.Errores.Add(error.Text);
                if (!result.GroupErrors.TryGetValue(error.Cause, out var group))
                    result.GroupErrors[error.Cause] = group = new List<string>();
                group.Add(error.Text);
            }
        }

        private static string Differences(IValidationHost host, ICollection<string> names, IDictionary<string, string> before)
        {
            int depth = host.Depth;
            if (depth != 0) return $"transacciones abiertas: {depth}";
            var after = host.Stamps(names);
            var changed = before.Keys.Union(after.Keys)
                .Where(k => !before.TryGetValue(k, out var a) || !after.TryGetValue(k, out var b) || a != b).ToList();
            return changed.Count == 0 ? null : "cambiaron: " + string.Join(", ", changed.Take(10));
        }

        private void Apply(IValidationHost host, List<Segment> segments, DryRunResult result,
            CancellationToken cancellationToken, Action<int, int, string> progress)
        {
            int inside = host.Depth;
            if (inside <= 0) throw new InvalidOperationException("No se pudo comprobar que la transacción quedara abierta.");
            string lost = null;
            Func<string> block = () =>
            {
                if (cancellationToken.IsCancellationRequested) return "Validación cancelada.";
                if (lost == null && host.Depth < inside)
                    lost = "Se perdió la transacción de la validación: puede haber cambios confirmados. Revisa la KB.";
                return lost;
            };

            var brokenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var brokenObjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int total = segments.Sum(s => s.Actions.Count), done = 0;
            long slowest = -1;
            string slowestText = null;
            foreach (var segment in segments)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = segment.Name ?? "";
                progress?.Invoke(done, total, name);
                done += segment.Actions.Count;
                if (brokenObjects.Contains(name) || DependsOn(segment, brokenNames))
                {
                    // Sus errores serían consecuencia del primero.
                    Log.Info($"[validacion-deshacer] '{name}' no se valida: depende de algo que falló.");
                    brokenObjects.Add(name);
                    Break(segment, brokenNames);
                    continue;
                }

                var description = $"'{name}' ({segment.Actions.Count} acc.: " +
                    string.Join(",", segment.Actions.Select(a => a.Tool).Distinct()) + ")";
                var watch = Stopwatch.StartNew();
                var run = host.Execute(segment.Actions.Select(Copy).ToList(), block);
                var ms = watch.ElapsedMilliseconds;
                Log.Info($"[GxBrain/Perf] validacion-deshacer: {description} → {ms}ms");
                if (ms > slowest) { slowest = ms; slowestText = description; }

                cancellationToken.ThrowIfCancellationRequested();
                block();
                if (lost != null) throw new ValidationBlockedException(lost);
                if (!result.GroupErrors.TryGetValue(name, out var errors)) result.GroupErrors[name] = errors = new List<string>();
                if (run.Success) continue;
                if (run.FailedTool == null) throw new ValidationBlockedException(run.Error);

                int index = Math.Min(run.ExecutedTools?.Count ?? 0, segment.Actions.Count - 1);
                var type = ActionTarget.TypeOf(segment.Actions[index])
                           ?? segment.Actions.Select(ActionTarget.TypeOf).FirstOrDefault(t => t != null);
                var error = run.Error ?? "error sin detalle";
                int cut = error.IndexOf(FailedSuffix, StringComparison.Ordinal);
                if (cut >= 0) error = error.Substring(0, cut);
                var text = name.Length == 0 ? error : (type == null ? name : type + ":" + name) + ": " + error;
                errors.Add(text);
                result.Errores.Add(text);
                brokenObjects.Add(name);
                Break(segment, brokenNames);
            }
            if (slowestText != null)
                Log.Info($"[GxBrain/Perf] validacion-deshacer: lo que más pesa: {slowestText} = {slowest}ms.");
        }

        // Nombres que no llegaron a existir (o a cambiar de firma) porque el tramo no se aplicó.
        private static void Break(Segment segment, HashSet<string> broken)
        {
            broken.UnionWith(ActionTarget.NamesCreatedByPlan(segment.Actions));
            foreach (var action in segment.Actions) broken.UnionWith(ActionTarget.SubtypesCreatedBy(action));
            bool signature = segment.Actions.Any(a =>
                a.Tool.StartsWith("add_sdt", StringComparison.OrdinalIgnoreCase)
                || a.Tool.StartsWith("add_external", StringComparison.OrdinalIgnoreCase)
                || Values(a).Any(v => v.IndexOf("parm(", StringComparison.OrdinalIgnoreCase) >= 0));
            if (signature && !string.IsNullOrEmpty(segment.Name)) broken.Add(segment.Name);
        }

        private static bool DependsOn(Segment segment, HashSet<string> broken)
            => broken.Count > 0 && segment.Actions.SelectMany(Values)
                .Any(v => Identifier.Matches(v).Cast<Match>().Any(m => broken.Contains(m.Value)));

        private static IEnumerable<string> Values(ToolCallEntry action)
            => action.Parameters.Where(p => p.Value != null && p.Key != "description" && p.Key != "title")
                .Select(p => p.Value.ToString());

        // Tramos seguidos del mismo objeto (los borrados seguidos van juntos, como al aplicar).
        private static List<Segment> Segments(List<ToolCallEntry> actions)
        {
            var list = CreateMoveFolding.Fold(actions).Actions;
            var owners = ActionTarget.AttributeOwnersInPlan(list);
            var segments = new List<Segment>();
            Segment current = null;
            bool deleting = false;
            foreach (var action in list)
            {
                // Sin objectType el motor no agrupa el atributo en un solo guardado.
                if (action.Tool == "add_transaction_attribute" && ActionTarget.TypeOf(action) == null)
                    action.Parameters["objectType"] = "Transaction";
                var name = ActionTarget.PhaseObjectOf(action, owners);
                bool delete = action.Tool == "delete_object";
                if (current == null || delete != deleting
                    || (!delete && !string.Equals(current.Name, name, StringComparison.OrdinalIgnoreCase)))
                    segments.Add(current = new Segment { Name = name });
                current.Actions.Add(action);
                deleting = delete;
            }
            return segments;
        }

        private static ICollection<string> TouchedNames(List<ToolCallEntry> actions)
        {
            var names = ActionTarget.NamesCreatedByPlan(actions);
            foreach (var action in actions)
                foreach (var pair in action.Parameters)
                    if (pair.Key != "description" && pair.Key != "title") CaseNames.Collect(pair.Value, names);
            return names;
        }

        private static ToolCallEntry Copy(ToolCallEntry a)
            => new ToolCallEntry
            {
                Tool = a?.Tool,
                Parameters = new Dictionary<string, object>(a?.Parameters ?? new Dictionary<string, object>())
            };
    }
}
