using System;
using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>
    /// Definición de un índice de usuario lo bastante completa para volver a crearlo (deshacer un drop).
    /// Pura: no toca el SDK. Un índice con miembros descendentes o sin atributo no se puede recrear
    /// con TableIndexStore.Create (solo crea miembros ascendentes), así que TryFrom lo rechaza.
    /// </summary>
    public sealed class IndexSnapshot
    {
        private IndexSnapshot(string name, bool isUnique, IReadOnlyList<string> columns)
        {
            Name = name;
            IsUnique = isUnique;
            Columns = columns;
        }

        public string Name { get; }
        public bool IsUnique { get; }
        public IReadOnlyList<string> Columns { get; }

        /// <summary>
        /// members: (nombre de la columna, si es descendente) en el orden del índice.
        /// Devuelve false si el índice no se puede recrear tal cual.
        /// </summary>
        public static bool TryFrom(string name, bool isUnique,
            IEnumerable<(string Column, bool Descending)> members, out IndexSnapshot snapshot)
        {
            snapshot = null;
            if (string.IsNullOrWhiteSpace(name)) return false;
            var list = members?.ToList() ?? new List<(string Column, bool Descending)>();
            if (list.Count == 0) return false;
            if (list.Any(m => m.Descending || string.IsNullOrWhiteSpace(m.Column))) return false;

            snapshot = new IndexSnapshot(name, isUnique, list.Select(m => m.Column).ToList());
            return true;
        }
    }
}
