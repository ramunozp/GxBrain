using System;
using System.Collections.Generic;

namespace GxBrain.Nexus.Plugin.Models
{
    /// <summary>
    /// Elige el modelo que reemplaza al seleccionado cuando éste deja de responder.
    /// Preferencia: primer modelo gratis saludable; si no hay, el primer modelo no gratis de la lista.
    /// </summary>
    public static class ModelReplacementPicker
    {
        /// <param name="current">Modelo que no responde (se excluye siempre).</param>
        /// <param name="orderedIds">IDs de la lista completa, en el orden en que se muestran.</param>
        /// <param name="hiddenIds">IDs no saludables u ocultos.</param>
        public static string Pick(string current, IEnumerable<string> orderedIds, ISet<string> hiddenIds)
        {
            if (orderedIds == null) return null;
            string firstPaid = null;
            foreach (var id in orderedIds)
            {
                if (string.IsNullOrWhiteSpace(id) || id == current) continue;
                if (hiddenIds != null && hiddenIds.Contains(id)) continue;
                if (FreeModelHealthChecker.IsFreeId(id)) return id;
                if (firstPaid == null) firstPaid = id;
            }
            return firstPaid;
        }
    }
}
