using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Logging;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Tope global del bloque de conocimiento (RAG + skills) de un <see cref="ContextAssemblyInput"/>.
    /// Si la suma supera el tope, recorta por prioridad inversa: universal (primero en recortarse) →
    /// mención → fase → tipo (último). Cada campo se recorta por secciones '##' (KnowledgeTrimmer) o
    /// se descarta si queda muy chico. Loguea cada recorte. Sin estado: opera sobre el input recibido.
    /// </summary>
    public static class KnowledgeBudget
    {
        private static readonly GxLogger Log = GxLogger.For<ContextService>();

        private const int MinUsefulChars = 1500;

        private sealed class Slot
        {
            public string Name;
            public int Tier;                       // 1 = tipo (máx. prioridad) … 4 = universal
            public Func<string> Get;
            public Action<string> Set;
        }

        public static void Apply(ContextAssemblyInput input, int maxChars, string lowerPrompt)
        {
            if (input == null || maxChars <= 0) return;

            var slots = new List<Slot>
            {
                new Slot { Name = "rag", Tier = 1, Get = () => input.Rag, Set = v => input.Rag = v },
                new Slot { Name = "typeSkill", Tier = 1, Get = () => input.TypeSkill, Set = v => input.TypeSkill = v },
                new Slot { Name = "phaseObjectsRag", Tier = 2, Get = () => input.PhaseObjectsRag, Set = v => input.PhaseObjectsRag = v },
                new Slot { Name = "mentionedRag", Tier = 3, Get = () => input.MentionedRag, Set = v => input.MentionedRag = v },
                new Slot { Name = "mentionedSkill", Tier = 3, Get = () => input.MentionedSkill, Set = v => input.MentionedSkill = v },
                new Slot { Name = "universalRag", Tier = 4, Get = () => input.UniversalRag, Set = v => input.UniversalRag = v },
                new Slot { Name = "universalSkill", Tier = 4, Get = () => input.UniversalSkill, Set = v => input.UniversalSkill = v },
            };

            int total = slots.Sum(s => (s.Get() ?? string.Empty).Length);
            if (total <= maxChars) return;

            int excess = total - maxChars;
            foreach (var slot in slots.OrderByDescending(s => s.Tier).ThenByDescending(s => (s.Get() ?? string.Empty).Length))
            {
                if (excess <= 0) break;
                var text = slot.Get();
                if (string.IsNullOrEmpty(text)) continue;

                var target = Math.Max(0, text.Length - excess);
                string trimmed = target < MinUsefulChars ? null : KnowledgeTrimmer.TrimToBudget(text, target, lowerPrompt);
                var newLen = trimmed?.Length ?? 0;
                slot.Set(trimmed);
                excess -= text.Length - newLen;
                Log.Warn($"[KnowledgeBudget] tope {maxChars} chars superado ({total}): '{slot.Name}' {text.Length} → {newLen}.");
            }
        }
    }
}
