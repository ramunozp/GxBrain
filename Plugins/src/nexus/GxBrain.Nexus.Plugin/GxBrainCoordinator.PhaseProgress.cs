using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GxBrain.Core.Localization;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;

namespace GxBrain.Nexus.Plugin
{
    // Avance de la fase en curso: qué objetos ya se aplicaron y si hay una aplicación en marcha. Una fase
    // termina solo cuando TODOS sus objetos se aplicaron, no con la primera acción que coincide.
    public partial class GxBrainCoordinator
    {
        private readonly object _phaseProgressLock = new object();
        private readonly HashSet<string> _phaseApplied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string _phaseAppliedKey;
        private int _applyRunning;

        private bool IsApplyInProgress
            => Volatile.Read(ref _applyRunning) != 0 || Volatile.Read(ref _diffInProgress) != 0;

        private string CurrentPhaseKey() => _phaseOrch.RunId + ":" + _phaseOrch.CurrentPhase?.Number;

        private void RecordPhaseApplied(List<ToolCallEntry> actions)
        {
            var current = _phaseOrch?.CurrentPhase;
            if (current == null || actions == null) return;
            var owners = ActionTarget.AttributeOwnersInPlan(actions);
            var renamed = ComputeToleratedPhaseRename(actions);
            var names = actions.SelectMany(a => new[]
                {
                    ActionTarget.NameOf(a), ActionTarget.PhaseObjectOf(a, owners),
                    ActionTarget.AddedAttributeName(a), ActionTarget.AutoKeyAttributeName(a)
                })
                .Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            if (renamed != null && names.Contains(renamed, StringComparer.OrdinalIgnoreCase))
                names.Add(current.ObjectNames[0]);
            lock (_phaseProgressLock)
            {
                var key = CurrentPhaseKey();
                if (_phaseAppliedKey != key) { _phaseApplied.Clear(); _phaseAppliedKey = key; }
                _phaseApplied.UnionWith(names);
            }
        }

        private bool CurrentPhaseHasApplied()
        {
            if (_phaseOrch?.CurrentPhase == null) return false;
            lock (_phaseProgressLock) return _phaseAppliedKey == CurrentPhaseKey() && _phaseApplied.Count > 0;
        }

        // Objetos de la fase actual que todavía no se aplicaron. Un módulo o carpeta que ya existe no falta.
        private List<string> PendingPhaseObjects()
        {
            var phase = _phaseOrch?.CurrentPhase;
            if (phase?.ObjectNames == null) return new List<string>();
            List<string> pending;
            lock (_phaseProgressLock)
            {
                bool samePhase = _phaseAppliedKey == CurrentPhaseKey();
                pending = phase.ObjectNames
                    .Where(n => !string.IsNullOrWhiteSpace(n) && !(samePhase && _phaseApplied.Contains(n)))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            var containers = pending.Where(n => phase.ObjectTypes != null && phase.ObjectTypes.TryGetValue(n, out var t)
                && (string.Equals(t, "Module", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t, "Folder", StringComparison.OrdinalIgnoreCase))).ToList();
            if (containers.Count == 0) return pending;
            var exists = CheckObjectsExistInKb(containers);
            return pending.Where(n => !(exists.TryGetValue(n, out var e) && e)).ToList();
        }

        // Aviso de fase a medias; vacío si la fase no aplicó nada todavía o ya está completa.
        private string DescribePendingPhaseObjects()
        {
            if (!CurrentPhaseHasApplied()) return "";
            var pending = PendingPhaseObjects();
            return pending.Count == 0 ? ""
                : Msg.PhaseIncomplete(_language, _phaseOrch.CurrentPhaseIndex, string.Join(", ", pending));
        }

        // Un plan de fases nuevo puede reemplazar al actual si la fase en curso no aplicó nada.
        private bool CanReplacePhasePlan() => !IsApplyInProgress && !CurrentPhaseHasApplied();

        // Mensaje si alguna carpeta o módulo destino (al crear o al mover) no existe ni lo crea el plan; null
        // si todo está bien. La validación en memoria y los temporales no comprueban el destino.
        private string FindMissingMoveTarget(List<ToolCallEntry> actions)
        {
            var targets = ContainerPath.DestinationsToCheck(actions);
            if (targets.Count == 0) return null;
            var exists = CheckObjectsExistInKb(targets);
            // Sin respuesta de la KB no se rechaza.
            var missing = targets.FirstOrDefault(t => exists.TryGetValue(t, out var e) && !e);
            return missing == null ? null : Msg.MoveTargetMissing(_language, missing);
        }
    }
}
