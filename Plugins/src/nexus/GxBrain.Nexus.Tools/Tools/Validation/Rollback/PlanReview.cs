using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Core.Validation;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    public sealed class ReviewError
    {
        public string Text { get; set; }
        /// <summary>Objeto del plan al que se atribuye.</summary>
        public string Cause { get; set; }
    }

    /// <summary>
    /// Revisión final del plan: objetos tocados y, si pueden romperse, quienes los usan (un nivel).
    /// Orden: constructor (antes de aplicar) → <see cref="Run"/> (aplicado, sin deshacer) →
    /// <see cref="Finish"/> (ya deshecho: lo que ya fallaba antes no se atribuye al plan).
    /// </summary>
    public sealed class PlanReview
    {
        private static readonly GxLogger Log = GxLogger.For<PlanReview>();
        public const int DefaultMaxObjects = 100;
        public static readonly TimeSpan DefaultMaxTime = TimeSpan.FromSeconds(30);

        private sealed class Found
        {
            public string Key, Label, Cause;
            public bool InPlan, Existed;
            public List<string> Errors;
        }

        private readonly IReviewHost _host;
        private readonly int _maxObjects;
        private readonly TimeSpan _maxTime;
        private readonly HashSet<string> _names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ToolCallEntry> _removedVariables;
        private readonly Dictionary<string, ReviewObject> _before = new Dictionary<string, ReviewObject>();
        private readonly Dictionary<string, IList<string>> _referencers = new Dictionary<string, IList<string>>();
        private readonly List<Found> _found = new List<Found>();
        private readonly List<string> _warnings = new List<string>();

        public PlanReview(IReviewHost host, IList<ToolCallEntry> actions, int maxObjects = DefaultMaxObjects,
            TimeSpan? maxTime = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _maxObjects = maxObjects;
            _maxTime = maxTime ?? DefaultMaxTime;
            _removedVariables = actions.Where(a => a.Tool == "remove_variable").ToList();
            _names.UnionWith(ActionTarget.NamesCreatedByPlan(actions));
            foreach (var action in actions)
            {
                if (action.Tool != null && action.Tool.StartsWith("delete", StringComparison.OrdinalIgnoreCase))
                    CaseNames.Collect(action.Parameters, _names);
                foreach (var key in new[] { "objectName", "name", "attributeName", "newName", "groupName" })
                    if (Text(action, key) is string value) _names.Add(value);
            }
            Safe("leer el estado previo", () =>
            {
                foreach (var key in _host.FindKeys(_names))
                {
                    var read = _host.Read(key);
                    if (read == null) continue;
                    _before[key] = read;
                    // Antes de aplicar: borrado el objeto, las referencias ya no se pueden pedir.
                    _referencers[key] = _host.Referencers(key);
                }
            });
        }

        /// <summary>Con el plan aplicado. Nunca guarda.</summary>
        public void Run(CancellationToken cancellationToken)
        {
            var watch = Stopwatch.StartNew();
            Safe("revisar los objetos", () =>
            {
                var touched = _host.FindKeys(_names).Union(_before.Keys).ToList();
                var affected = new Dictionary<string, string>(); // referenciador → objeto que lo rompe
                int skipped = 0;
                foreach (var key in touched)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var now = _host.Read(key);
                    _before.TryGetValue(key, out var old);
                    if (now != null)
                    {
                        if (watch.Elapsed > _maxTime) skipped++;
                        else Check(key, now, now.Name, true, old != null);
                    }
                    if (old == null) continue;
                    var lost = now == null ? new List<string>() : old.Members.Except(now.Members).ToList();
                    if (now != null && now.Name == old.Name && now.Parm == old.Parm && lost.Count == 0) continue;
                    var users = new List<string>(_referencers[key]);
                    // Un atributo que sale de una Transaction lo usan quienes referencian al atributo.
                    foreach (var member in lost.Where(m => m.StartsWith("attr:", StringComparison.Ordinal)))
                        foreach (var attribute in _host.FindKeys(new[] { member.Substring(5).Split('|')[0] }))
                            users.AddRange(_host.Referencers(attribute));
                    foreach (var user in users)
                        if (!affected.ContainsKey(user)) affected[user] = old.Name;
                }

                int count = 0;
                foreach (var pair in affected.Where(p => !touched.Contains(p.Key)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (count >= _maxObjects || watch.Elapsed > _maxTime) { skipped++; continue; }
                    var user = _host.Read(pair.Key);
                    if (user == null) continue;
                    count++;
                    Check(pair.Key, user, pair.Value, false, true);
                }
                if (skipped > 0)
                    Warn($"Revisión incompleta: quedaron {skipped} objeto(s) sin revisar (tope de {_maxObjects} " +
                         $"objetos o {_maxTime.TotalSeconds:0} s).");
                Log.Info($"[GxBrain/Perf] revisión final: {touched.Count} tocados, {count} referenciadores, " +
                         $"{watch.ElapsedMilliseconds}ms.");
            }, cancellationToken);
        }

        /// <summary>Con todo ya deshecho: descarta lo que ya fallaba antes del plan.</summary>
        public List<ReviewError> Finish(List<string> warnings)
        {
            var errors = new List<ReviewError>();
            foreach (var found in _found)
            {
                IList<string> previous = new List<string>();
                if (found.Existed) Safe($"comprobar si {found.Label} ya fallaba", () => previous = _host.Errors(found.Key));
                var added = found.Errors.Except(previous).ToList();
                if (added.Count < found.Errors.Count)
                    Warn($"{found.Label}: ya tenía errores antes del plan: " +
                         string.Join(" | ", found.Errors.Intersect(previous)));
                if (added.Count == 0) continue;
                errors.Add(new ReviewError
                {
                    Cause = found.Cause,
                    Text = found.Label + ": " + (found.InPlan ? "" : "quedaría con error por este cambio: ") +
                           string.Join(" | ", added)
                });
            }
            warnings.AddRange(_warnings);
            return errors;
        }

        private void Check(string key, ReviewObject obj, string cause, bool inPlan, bool existed)
        {
            var label = obj.Type + ":" + obj.Name;
            Safe("validar " + label, () =>
            {
                var errors = _host.Errors(key).ToList();
                if (inPlan) errors.AddRange(StillUsed(key, obj.Name, errors));
                if (errors.Count > 0)
                    _found.Add(new Found { Key = key, Label = label, Cause = cause, InPlan = inPlan, Existed = existed, Errors = errors });
            });
        }

        // GeneXus no siempre protesta por una variable quitada que el código todavía usa: se mira el texto.
        private IEnumerable<string> StillUsed(string key, string name, IList<string> errors)
        {
            var removed = _removedVariables
                .Where(a => string.Equals(Text(a, "objectName"), name, StringComparison.OrdinalIgnoreCase))
                .Select(a => Text(a, "variableName")?.TrimStart('&'))
                .Where(v => !string.IsNullOrEmpty(v)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (removed.Count == 0) return Enumerable.Empty<string>();
            var declared = new HashSet<string>(_host.Variables(key), StringComparer.OrdinalIgnoreCase);
            var code = GeneXusCodeSanitizer.Clean(_host.Code(key) ?? "");
            return removed.Where(v => !declared.Contains(v)
                    && Regex.IsMatch(code, "&" + Regex.Escape(v) + @"(?![\p{L}\p{Nd}_])", RegexOptions.IgnoreCase)
                    && !errors.Any(e => e.IndexOf(v, StringComparison.OrdinalIgnoreCase) >= 0))
                .Select(v => $"la variable &{v} se quitó pero el código la sigue usando.").ToList();
        }

        private static string Text(ToolCallEntry action, string key)
            => action.Parameters != null && action.Parameters.TryGetValue(key, out var v) && v != null
               && !string.IsNullOrWhiteSpace(v.ToString()) ? v.ToString() : null;

        private void Safe(string what, Action work, CancellationToken cancellationToken = default(CancellationToken))
        {
            try { work(); }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested) throw;
                Log.Error($"[revisión final] No se pudo {what}.", ex);
                Warn($"Revisión incompleta: no se pudo {what}: {ex.Message}");
            }
        }

        private void Warn(string text)
        {
            Log.Warn("[revisión final] " + text);
            _warnings.Add(text);
        }
    }
}
