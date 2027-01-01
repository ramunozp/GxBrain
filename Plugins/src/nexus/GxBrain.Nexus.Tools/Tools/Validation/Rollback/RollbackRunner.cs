using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    public sealed class ProbeOptions
    {
        /// <summary>Aplica solo las primeras N acciones (-1 = todas).</summary>
        public int StopAfter { get; set; } = -1;
        /// <summary>Lanza una excepción tras N acciones (-1 = nunca).</summary>
        public int ThrowAfter { get; set; } = -1;
        public int Repeat { get; set; } = 1;
    }

    public sealed class ProbeActionResult
    {
        public int Iteration { get; set; }
        public int Index { get; set; }
        public string Tool { get; set; }
        public bool Success { get; set; }
        public string Error { get; set; }
        public long Ms { get; set; }
    }

    public sealed class ProbeIteration
    {
        public int Iteration { get; set; }
        public long ApplyMs { get; set; }
        public long RollbackMs { get; set; }
        public long PhotoMs { get; set; }
        public int OpenTransactions { get; set; }
        public int DifferenceCount { get; set; }
        public List<SnapshotDifference> Differences { get; set; }
    }

    public sealed class ProbeReport
    {
        public bool Identical { get; set; }
        public int OpenTransactions { get; set; }
        public long FirstPhotoMs { get; set; }
        public List<ProbeActionResult> Actions { get; } = new List<ProbeActionResult>();
        public List<ProbeIteration> Iterations { get; } = new List<ProbeIteration>();
        /// <summary>Lo que cambió sin hacer nada (excluido de las diferencias).</summary>
        public List<string> ChangesByItself { get; } = new List<string>();
        public List<string> Problems { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>Foto → transacción → acciones → deshacer siempre → foto → comparación.</summary>
    public static class RollbackRunner
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(RollbackRunner));
        public const int MaxDifferences = 200;
        private const int MaxValueLength = 160;

        public static ProbeReport Run(IRollbackHost host, IList<ToolCallEntry> actions, ProbeOptions options)
        {
            var report = new ProbeReport();
            if (!CanStart(host, report)) return report;

            // Las dos primeras fotos parten de cachés limpias: así "cambia solo" no incluye cachés viejas.
            if (!Cleanup(host, report)) return report;
            var held = host.Hold(null);
            var watch = Stopwatch.StartNew();
            var first = host.Photo(PhotoKind.Full, held);
            report.FirstPhotoMs = watch.ElapsedMilliseconds;
            var second = host.Photo(PhotoKind.Full, held);
            var selfChanges = SnapshotComparer.Compare(first, second);
            AddSelfChanges(report, selfChanges);
            var volatileIds = new HashSet<string>(selfChanges.Select(d => d.Id), StringComparer.Ordinal);
            AddFailures(report, first);
            AddFailures(report, second);

            // Sin acciones solo interesan las dos fotos: no se abre ninguna transacción.
            if (actions.Count == 0)
            {
                report.OpenTransactions = host.Depth;
                report.Identical = report.Problems.Count == 0 && report.OpenTransactions == 0;
                return report;
            }

            bool identical = true;
            int repeat = Math.Max(1, options.Repeat);
            for (int iteration = 1; iteration <= repeat; iteration++)
            {
                var it = new ProbeIteration { Iteration = iteration };
                report.Iterations.Add(it);
                Apply(host, actions, options, report, it);
                if (!Settle(host, report, it)) break;

                watch.Restart();
                var after = host.Photo(PhotoKind.Full, held);
                it.PhotoMs = watch.ElapsedMilliseconds;
                AddFailures(report, after);
                var excluded = new List<SnapshotDifference>();
                if (!Record(it, SnapshotComparer.Exclude(SnapshotComparer.Compare(second, after), volatileIds, excluded)))
                    identical = false;
            }
            return Close(host, report, identical);
        }

        /// <summary>
        /// Un caso contra la base de datos del inicio del bloque: la foto previa solo lee objetos y memorias,
        /// la posterior además pide a SQL Server la suma de cada tabla.
        /// </summary>
        public static ProbeReport RunQuick(IRollbackHost host, IList<ToolCallEntry> actions, ProbeOptions options,
            KbSnapshot blockDatabase)
        {
            var report = new ProbeReport();
            if (!CanStart(host, report) || !Cleanup(host, report)) return report;
            var held = host.Hold(actions);
            var before = host.Photo(PhotoKind.World, held);
            AddFailures(report, before);
            foreach (var section in blockDatabase.Sections.Where(s => s.Key.StartsWith("base-de-datos", StringComparison.Ordinal)))
                foreach (var entry in section.Value) before.Add(section.Key, entry.Key, entry.Value);

            bool identical = true;
            int repeat = Math.Max(1, options.Repeat);
            for (int iteration = 1; iteration <= repeat; iteration++)
            {
                var it = new ProbeIteration { Iteration = iteration };
                report.Iterations.Add(it);
                Apply(host, actions, options, report, it);
                if (!Settle(host, report, it)) break;

                var watch = Stopwatch.StartNew();
                var after = host.Photo(PhotoKind.Quick, held);
                it.PhotoMs = watch.ElapsedMilliseconds;
                AddFailures(report, after);
                if (!Record(it, SnapshotComparer.Compare(before, after))) identical = false;
            }
            return Close(host, report, identical);
        }

        internal static bool CanStart(IRollbackHost host, ProbeReport report)
        {
            int depth = host.Depth;
            report.OpenTransactions = depth;
            if (depth == 0) return true;
            report.Problems.Add(depth < 0
                ? "No se pudo contar las transacciones abiertas: la prueba no se ejecuta."
                : $"Ya había {depth} transacción(es) abierta(s): la prueba no se ejecuta.");
            return false;
        }

        internal static bool Cleanup(IRollbackHost host, ProbeReport report)
        {
            try
            {
                host.Cleanup();
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("[probe_rollback] No se pudieron limpiar las cachés.", ex);
                report.Problems.Add("No se pudieron limpiar las cachés: " + ex.Message);
                return false;
            }
        }

        // Tras deshacer: sin transacción abierta comprobada no se toma ninguna foto.
        private static bool Settle(IRollbackHost host, ProbeReport report, ProbeIteration it)
        {
            it.OpenTransactions = host.Depth;
            if (it.OpenTransactions != 0)
            {
                report.Problems.Add(it.OpenTransactions < 0
                    ? "No se pudo contar las transacciones tras deshacer: no se toma la foto."
                    : $"Quedaron {it.OpenTransactions} transacción(es) abierta(s) tras deshacer: no se toma la foto.");
                return false;
            }
            return Cleanup(host, report);
        }

        private static bool Record(ProbeIteration it, List<SnapshotDifference> differences)
        {
            it.DifferenceCount = differences.Count;
            it.Differences = differences.Take(MaxDifferences).Select(Shorten).ToList();
            return differences.Count == 0;
        }

        private static ProbeReport Close(IRollbackHost host, ProbeReport report, bool identical)
        {
            report.OpenTransactions = host.Depth;
            report.Identical = identical && report.OpenTransactions == 0 && report.Problems.Count == 0;
            return report;
        }

        // Lo que cambia sin hacer nada impide comprobar esa parte: es un fallo.
        internal static void AddSelfChanges(ProbeReport report, IEnumerable<SnapshotDifference> changes)
        {
            foreach (var d in changes)
            {
                var text = $"{d.Section}: {d.Key} ({d.Kind})";
                report.ChangesByItself.Add(text);
                report.Problems.Add("Cambia sin hacer nada, no se puede comprobar: " + text);
            }
        }

        private static void Apply(IRollbackHost host, IList<ToolCallEntry> actions, ProbeOptions options,
            ProbeReport report, ProbeIteration it)
        {
            // La misma revisión final que la validación, para que la tabla la ejercite.
            var review = host is IReviewHost reader ? new PlanReview(reader, actions) : null;
            var watch = Stopwatch.StartNew();
            bool begun = false, applied = false;
            try
            {
                host.Begin();
                begun = true;
                int inside = host.Depth;
                if (inside <= 0) throw new InvalidOperationException("No se pudo comprobar que la transacción quedara abierta.");

                int count = actions.Count;
                if (options.StopAfter >= 0) count = Math.Min(count, options.StopAfter);
                bool provoked = options.ThrowAfter >= 0 && (options.StopAfter < 0 || options.ThrowAfter < options.StopAfter);
                if (provoked) count = Math.Min(count, options.ThrowAfter);
                if (count > 0) Execute(host, actions.Take(count).ToList(), report, it.Iteration, inside);
                if (review != null && !provoked && count == actions.Count
                    && report.Actions.All(a => a.Iteration != it.Iteration || a.Success))
                {
                    review.Run(CancellationToken.None);
                    applied = true;
                }
                if (provoked)
                    throw new InvalidOperationException($"Excepción provocada tras {count} acción(es) (throwAfter).");
            }
            catch (Exception ex)
            {
                Log.Warn($"[probe_rollback] Aplicación interrumpida: {ex.Message}");
                report.Warnings.Add("Aplicación interrumpida: " + ex.Message);
                if (begun && host.Depth <= 0) report.Problems.Add("Sin transacción de prueba comprobada: " + ex.Message);
            }
            finally
            {
                it.ApplyMs = watch.ElapsedMilliseconds;
                watch.Restart();
                if (begun)
                {
                    try { host.RollbackTo(0); }
                    catch (Exception ex)
                    {
                        Log.Error("[probe_rollback] Falló el deshacer.", ex);
                        report.Problems.Add("Falló el deshacer: " + ex.Message);
                    }
                }
                it.RollbackMs = watch.ElapsedMilliseconds;
            }
            if (applied && host.Depth == 0) AddReview(host, review, actions, report, it.Iteration);
        }

        // Un error de la revisión cuenta como fallo de la última acción sobre el objeto que lo causa.
        private static void AddReview(IRollbackHost host, PlanReview review, IList<ToolCallEntry> actions,
            ProbeReport report, int iteration)
        {
            if (!Cleanup(host, report)) return;
            var warnings = new List<string>();
            var errors = review.Finish(warnings);
            report.Warnings.AddRange(warnings);
            foreach (var error in errors)
            {
                int index = Enumerable.Range(0, actions.Count)
                    .Where(i => actions[i].Parameters != null && actions[i].Parameters.TryGetValue("objectName", out var n)
                                && string.Equals(n?.ToString(), error.Cause, StringComparison.OrdinalIgnoreCase))
                    .DefaultIfEmpty(actions.Count - 1).Last();
                var failed = new ProbeActionResult
                {
                    Iteration = iteration, Index = index, Tool = actions[index].Tool, Error = error.Text
                };
                int at = report.Actions.FindIndex(a => a.Iteration == iteration && a.Index == index);
                if (at < 0) report.Actions.Add(failed);
                else if (report.Actions[at].Success) report.Actions[at] = failed;
                else report.Actions[at].Error += " | " + error.Text;
            }
        }

        private static void Execute(IRollbackHost host, List<ToolCallEntry> plan, ProbeReport report, int iteration, int inside)
        {
            string blocked = null;
            bool nested = false;
            Func<string> check = () =>
            {
                int depth = host.Depth;
                if (blocked == null && depth < inside)
                {
                    blocked = depth < 0
                        ? "No se pudo contar las transacciones durante la prueba. Se detiene."
                        : "Una tool cerró la transacción de la prueba: puede haber confirmado cambios. Se detiene.";
                    report.Problems.Add(blocked);
                }
                if (!nested && depth > inside)
                {
                    nested = true;
                    report.Problems.Add($"Quedaron {depth - inside} transacción(es) anidada(s) sin cerrar.");
                }
                return blocked;
            };

            // Copia: el motor modifica las acciones y el plan se repite.
            var copy = plan.Select(a => new ToolCallEntry
            {
                Tool = a.Tool,
                Parameters = new Dictionary<string, object>(a.Parameters ?? new Dictionary<string, object>())
            }).ToList();
            var watch = Stopwatch.StartNew();
            var result = host.Execute(copy, check);
            check();

            int done = result.ExecutedTools?.Count ?? 0;
            for (int i = 0; i < done && i < plan.Count; i++)
                report.Actions.Add(new ProbeActionResult { Iteration = iteration, Index = i, Tool = plan[i].Tool, Success = true });
            if (!result.Success)
            {
                int failed = Enumerable.Range(done, Math.Max(0, plan.Count - done))
                    .Where(i => string.Equals(plan[i].Tool, result.FailedTool, StringComparison.OrdinalIgnoreCase))
                    .DefaultIfEmpty(Math.Min(done, plan.Count - 1)).First();
                report.Actions.Add(new ProbeActionResult
                {
                    Iteration = iteration, Index = failed, Tool = plan[failed].Tool, Error = result.Error,
                    Ms = watch.ElapsedMilliseconds
                });
            }
        }

        internal static void AddFailures(ProbeReport report, KbSnapshot photo)
        {
            foreach (var failure in photo.Failures)
                if (!report.Problems.Contains(failure)) report.Problems.Add(failure);
        }

        private static SnapshotDifference Shorten(SnapshotDifference d)
        {
            d.Before = Cut(d.Before);
            d.After = Cut(d.After);
            return d;
        }

        private static string Cut(string value)
            => value == null || value.Length <= MaxValueLength ? value : value.Substring(0, MaxValueLength) + "…";
    }
}
