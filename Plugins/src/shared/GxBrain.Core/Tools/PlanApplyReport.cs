using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Formatting;
using GxBrain.Core.Localization;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Qué pasó con cada objeto de un plan que se aplica objeto por objeto, con su ventana de diferencias.
    /// El informe los nombra a todos: antes solo quedaba el resultado del último.
    /// </summary>
    public sealed class PlanApplyReport
    {
        private readonly TouchedTargets _applied;
        private int _appliedCount;
        private readonly List<string> _rejected = new List<string>();
        private readonly List<KeyValuePair<string, string>> _failed = new List<KeyValuePair<string, string>>();

        /// <param name="plan">Plan entero, antes de agruparlo por objeto (ver TouchedTargets).</param>
        public PlanApplyReport(IEnumerable<ToolCallEntry> plan = null) => _applied = new TouchedTargets(plan);

        public void Applied(string name) { _applied.AddObject(name); _appliedCount++; }

        /// <summary>Grupo aplicado: sus acciones dicen qué es objeto y qué es atributo.</summary>
        public void Applied(IEnumerable<ToolCallEntry> actions)
        {
            foreach (var a in actions) _applied.Add(a);
            _appliedCount++;
        }
        public void Rejected(string name) => _rejected.Add(name);
        public void Failed(string name, string error) => _failed.Add(new KeyValuePair<string, string>(name, error));

        /// <summary>true si se escribió todo.</summary>
        public bool AllApplied => _appliedCount > 0 && _rejected.Count == 0 && _failed.Count == 0;

        /// <summary>true si una parte se escribió y otra no.</summary>
        public bool Partial => _appliedCount > 0 && !AllApplied;

        /// <summary>Texto para el usuario cuando se escribió algo; null si no se escribió nada.</summary>
        public string Message(string language)
        {
            if (_appliedCount == 0) return null;
            var steps = new List<string> { GxBrainBlocks.Done(Msg.AppliedObjectsList(language, _applied)) };
            if (_rejected.Count > 0) steps.Add(GxBrainBlocks.Failed(Msg.RejectedObjectsList(language, Distinct(_rejected))));
            steps.AddRange(_failed.Select(f => GxBrainBlocks.Failed(Msg.FailedObject(language, f.Key, OneLine(f.Value)))));
            return GxBrainBlocks.Action(Msg.WroteToKb(language), steps);
        }

        private static string OneLine(string text) =>
            string.Join(" ", (text ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries));

        private static List<string> Distinct(IEnumerable<string> names) =>
            names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
