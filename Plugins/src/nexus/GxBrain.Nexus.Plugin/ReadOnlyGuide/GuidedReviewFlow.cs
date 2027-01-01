using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Guided;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.ReadOnlyGuide
{
    /// <summary>Qué devolvió una llamada de apply con solo lectura.</summary>
    public enum GuidedApplyKind
    {
        /// <summary>Primera vez: se entregó la guía.</summary>
        Guide,
        /// <summary>Revisión: falta algo en la KB; la fase no avanza.</summary>
        Pending,
        /// <summary>Revisión: todo está en la KB; la fase puede avanzar.</summary>
        Complete,
        /// <summary>Plan ya revisado como completo: no vuelve a dar la guía ni avanza la fase otra vez.</summary>
        AlreadyComplete
    }

    public sealed class GuidedApplyResult
    {
        public GuidedApplyKind Kind { get; set; }
        public string Text { get; set; }
        /// <summary>Pendiente solo por comprobaciones no legibles: lo puede confirmar el usuario (confirmed).</summary>
        public bool OnlyUnverifiable { get; set; }
    }

    /// <summary>
    /// Máquina de estados de la guía con solo lectura, por plan (planId). Primera llamada: guía. Segunda: revisión
    /// leyendo la KB. Estado de instancia (no estático) del coordinador; sin I/O propia: la lectura llega por delegado.
    /// </summary>
    public sealed class GuidedReviewFlow
    {
        private static readonly GxLogger Log = GxLogger.For<GuidedReviewFlow>();

        private sealed class Entry
        {
            public List<ToolCallEntry> Actions;
            // El usuario confirmó (confirmed) lo que no se puede leer: no se vuelve a pedir ni a ejecutar.
            public bool UnverifiableConfirmed;
        }

        private readonly object _gate = new object();
        private readonly Dictionary<string, Entry> _plans = new Dictionary<string, Entry>(StringComparer.Ordinal);
        // Planes ya revisados como completos: recordados aquí, sin depender de la caché SQL.
        private readonly HashSet<string> _completed = new HashSet<string>(StringComparer.Ordinal);

        public bool IsGuided(string planId)
        {
            if (string.IsNullOrEmpty(planId)) return false;
            lock (_gate) return _plans.ContainsKey(planId);
        }

        /// <summary>Quita el plan del seguimiento (aplicado de verdad o descartado).</summary>
        public void Forget(string planId)
        {
            if (string.IsNullOrEmpty(planId)) return;
            lock (_gate) _plans.Remove(planId);
        }

        /// <summary>
        /// Primera llamada: guía. Siguientes: revisión de lo que falta en la KB. Un plan ya completo no vuelve a dar la guía.
        /// </summary>
        /// <param name="phaseLine">Encabezado de fase para la guía (en qué fase va y cuántos objetos), o null sin fases.</param>
        public GuidedApplyResult Apply(string planId, IList<ToolCallEntry> actions, string language,
            Func<ToolCallEntry, string> currentText, GuidedReadRunner.ReadTool read, bool confirmed = false, string phaseLine = null)
        {
            var list = (actions ?? new List<ToolCallEntry>()).ToList();
            planId = planId ?? string.Empty;
            Entry entry;
            lock (_gate)
            {
                if (_completed.Contains(planId))
                    return new GuidedApplyResult
                    {
                        Kind = GuidedApplyKind.AlreadyComplete,
                        Text = Core.Localization.Msg.ReviewComplete(language)
                    };
                if (!_plans.TryGetValue(planId, out entry))
                {
                    // Primero se arma la guía: si falla, el plan no queda registrado (la siguiente llamada daría la guía, no una revisión).
                    var guide = BuildGuide(list, language, currentText, phaseLine);
                    if (guide == null)
                        return new GuidedApplyResult { Kind = GuidedApplyKind.Pending, Text = GuidedReadOnlyTexts.GuideFailed(language) };
                    _plans[planId] = new Entry { Actions = list };
                    return new GuidedApplyResult
                    {
                        Kind = GuidedApplyKind.Guide,
                        Text = guide + "\n\n" + GuidedReadOnlyTexts.AskForReview(language)
                    };
                }
            }

            var checks = GuidedChecklist.Build(entry.Actions, language);
            // Una lista vacía de comprobaciones con acciones no es «completo».
            if (checks.Count == 0 && entry.Actions.Count > 0)
                return new GuidedApplyResult
                {
                    Kind = GuidedApplyKind.Pending,
                    Text = GuidedReadOnlyTexts.NoChecks(language) + "\n" + GuidedReadOnlyTexts.AskForReview(language)
                };

            // Lo no legible (acción sin lectura) lo confirma solo el usuario, con confirmed; lo legible sigue exigiéndose.
            var unverifiable = checks.Where(c => c.Kind == "unverifiable").ToList();
            var readable = checks.Where(c => c.Kind != "unverifiable").ToList();
            bool unverifiableConfirmed;
            lock (_gate)
            {
                if (confirmed && unverifiable.Count > 0) entry.UnverifiableConfirmed = true;
                unverifiableConfirmed = entry.UnverifiableConfirmed;
            }

            var missingReadable = GuidedReadRunner.MissingDetailed(readable, read);
            // Las comprobaciones no legibles no leen la KB: solo dan su texto.
            var missingUnverifiable = unverifiableConfirmed
                ? new List<string>()
                : GuidedReadRunner.MissingTexts(unverifiable, read);
            if (missingReadable.Count == 0 && missingUnverifiable.Count == 0)
            {
                Finish(planId);
                return new GuidedApplyResult
                {
                    Kind = GuidedApplyKind.Complete,
                    Text = Core.Localization.Msg.ReviewComplete(language)
                };
            }

            // Lo que se lee y falta, agrupado por objeto: un objeto que no existe ocupa una sola línea.
            var grouped = GuidedReviewGrouping.Group(entry.Actions, missingReadable, language);

            // Dos listas separadas: «Falta» (se lee y no está) y «No lo puedo comprobar» (lo confirma el usuario).
            var lines = new List<string>();
            if (grouped.Lines.Count > 0)
            {
                lines.Add(GuidedReadOnlyTexts.ReviewPendingObjects(language, grouped.PendingObjects, grouped.PendingAttributes));
                lines.Add(GuidedReadOnlyTexts.MissingHeader(language));
                lines.AddRange(grouped.Lines.Select(m => "- " + m));
                lines.Add(GuidedReadOnlyTexts.AskForReview(language));
            }
            if (missingUnverifiable.Count > 0)
            {
                lines.Add(GuidedReadOnlyTexts.UnverifiableHeader(language));
                lines.AddRange(missingUnverifiable.Select(m => "- " + m));
                lines.Add(GuidedReadOnlyTexts.ConfirmHint(language));
            }
            return new GuidedApplyResult
            {
                Kind = GuidedApplyKind.Pending,
                Text = string.Join("\n", lines),
                OnlyUnverifiable = grouped.Lines.Count == 0
            };
        }

        /// <summary>Si el usuario ya confirmó las comprobaciones no legibles de este plan (confirmed).</summary>
        public bool IsUnverifiableConfirmed(string planId)
        {
            if (string.IsNullOrEmpty(planId)) return false;
            lock (_gate) return _plans.TryGetValue(planId, out var e) && e.UnverifiableConfirmed;
        }

        /// <summary>
        /// Con el plan ya guiado y solo lectura desactivado: quita las acciones cuyas comprobaciones ya se cumplen
        /// en la KB (lo que el usuario hizo a mano). Plan no guiado: la lista vuelve igual.
        /// </summary>
        public List<ToolCallEntry> DropSatisfied(string planId, IList<ToolCallEntry> actions, string language,
            GuidedReadRunner.ReadTool read, out int dropped)
        {
            dropped = 0;
            var list = (actions ?? new List<ToolCallEntry>()).ToList();
            if (!IsGuided(planId)) return list;

            // Se decide por objeto: si el plan borra (o renombra) un objeto y también lo crea, no se quita ninguna de sus acciones.
            var protectedObjects = ObjectsDeletedAndCreated(list);
            bool confirmedBefore = IsUnverifiableConfirmed(planId);
            var kept = new List<ToolCallEntry>();
            foreach (var action in list)
            {
                var target = ActionTarget.NameOf(action);
                if (target != null && protectedObjects.Contains(target)) { kept.Add(action); continue; }
                var checks = GuidedChecklist.Build(new List<ToolCallEntry> { action }, language);
                // Acción sin lectura: solo se da por hecha si el usuario la confirmó antes (no se vuelve a ejecutar).
                if (checks.Count > 0 && checks.All(c => c.Kind == "unverifiable"))
                {
                    if (confirmedBefore) dropped++; else kept.Add(action);
                    continue;
                }
                bool satisfied = checks.Count > 0 && GuidedReadRunner.MissingTexts(checks, read).Count == 0;
                if (satisfied) { dropped++; continue; }
                kept.Add(action);
            }
            if (dropped > 0) Log.Info($"[ReadOnly] plan {planId}: {dropped} acción(es) ya presentes en la KB, no se vuelven a crear.");
            return kept;
        }

        // Objetos que el plan borra o renombra y a la vez crea (mismo nombre).
        private static HashSet<string> ObjectsDeletedAndCreated(IList<ToolCallEntry> actions)
        {
            var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                var name = ActionTarget.NameOf(a);
                if (name == null) continue;
                var tool = ToolNameNormalizer.Normalize(a.Tool) ?? string.Empty;
                if (string.Equals(tool, "delete_object", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(tool, "rename_object", StringComparison.OrdinalIgnoreCase))
                    removed.Add(name);
                else if (string.Equals(tool, "create_object", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(tool, "create_subtype_group", StringComparison.OrdinalIgnoreCase))
                    created.Add(name);
            }
            removed.IntersectWith(created);
            return removed;
        }

        // Arma la guía; null si falla (se registra en el log, sin propagar).
        private static string BuildGuide(IList<ToolCallEntry> list, string language, Func<ToolCallEntry, string> currentText, string phaseLine)
        {
            try
            {
                return GuidedStepsBuilder.Build(list, language, currentText, phaseLine);
            }
            catch (Exception ex)
            {
                Log.Error("[ReadOnly] No se pudo armar la guía del plan.", ex);
                return null;
            }
        }

        // Plan revisado como completo: sale de los activos y queda recordado en la instancia.
        private void Finish(string planId)
        {
            lock (_gate)
            {
                _plans.Remove(planId);
                _completed.Add(planId);
            }
        }
    }
}
