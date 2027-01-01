using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using GxBrain.Core.Models;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Plugin.ReadOnlyGuide
{
    /// <summary>Clave estable de un plan guiado (función pura, sin estado).</summary>
    public static class GuidedPlanKey
    {
        /// <summary>Clave del plan guiado: su planId, o un hash estable de las acciones si llegó en línea.</summary>
        public static string Of(string planId, IList<ToolCallEntry> actions)
        {
            if (!string.IsNullOrWhiteSpace(planId)) return planId;
            // Forma canónica (tool en minúscula, parámetros ordenados por nombre, valores como texto): la clave no cambia
            // entre guiar, revisar y aplicar, aunque el JSON que vuelve del chat traiga otro orden o tipos distintos.
            var canonical = (actions ?? new List<ToolCallEntry>()).Select(a => new
            {
                tool = (a?.Tool ?? "").ToLowerInvariant(),
                args = (a?.Parameters ?? new Dictionary<string, object>())
                    .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(kv => kv.Key.ToLowerInvariant() + "=" + Convert.ToString(kv.Value, System.Globalization.CultureInfo.InvariantCulture))
                    .ToList()
            }).ToList();
            var json = JsonConvert.SerializeObject(canonical);
            using (var sha = SHA256.Create())
                return "inline:" + Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(json)));
        }
    }
}
