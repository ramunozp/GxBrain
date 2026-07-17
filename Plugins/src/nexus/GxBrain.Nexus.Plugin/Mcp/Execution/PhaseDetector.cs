using System;
using System.Collections.Generic;

namespace GxBrain.Nexus.Plugin.Mcp.Execution
{
    public enum ModelTier { Free, PaidStandard, PaidLarge }

    public static class PhaseDetector
    {
        private static readonly HashSet<string> LargeModelKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "gpt-4", "gpt-4o", "claude-opus", "claude-sonnet", "gemini-pro", "gemini-ultra",
            "deepseek-r1", "o1", "o3"
        };

        public static ModelTier GetModelTier(string model)
        {
            if (string.IsNullOrWhiteSpace(model)) return ModelTier.PaidStandard;
            var ml = model.ToLowerInvariant();
            if (ml.Contains("free") || ml.Contains("trial")) return ModelTier.Free;
            foreach (var kw in LargeModelKeywords)
                if (ml.Contains(kw.ToLowerInvariant())) return ModelTier.PaidLarge;
            return ModelTier.PaidStandard;
        }

        /// <summary>Devuelve (maxObjectsPerPhase, maxCharsPerPhase, maxPartsPerPhase).</summary>
        public static (int maxObj, int maxChars, int maxParts) GetPhaseLimits(ModelTier tier)
        {
            switch (tier)
            {
                case ModelTier.Free:      return (1,  600, 2);
                case ModelTier.PaidLarge: return (3, 2000, 4);
                default:                  return (2, 1500, 3);
            }
        }

        /// <summary>
        /// Determina si el pedido debe dividirse en fases.
        /// knownObjectNames: nombres conocidos de la KB para detectar menciones.
        /// </summary>
        public static bool ShouldUsePhases(string prompt, string model, HashSet<string> knownObjectNames)
        {
            if (string.IsNullOrWhiteSpace(prompt)) return false;
            var tier   = GetModelTier(model);
            var limits = GetPhaseLimits(tier);

            // Criterio 1: 2+ objetos distintos mencionados
            int mentioned = 0;
            if (knownObjectNames != null)
            {
                foreach (var name in knownObjectNames)
                {
                    if (prompt.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        mentioned++;
                        if (mentioned >= 2) return true;
                    }
                }
            }

            // Criterio 2: prompt más largo que el límite del modelo
            if (prompt.Length > limits.maxChars) return true;

            return false;
        }
    }
}
