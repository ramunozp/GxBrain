using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Descriptors;
using Artech.Architecture.Common.Objects;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Base
{
    /// <summary>
    /// Consultas directas de objetos de la KB por nombre o tipo, sin recorrer todos los objetos
    /// (se llaman en el hilo de UI). El recorrido completo queda solo si la consulta del SDK falla.
    /// </summary>
    public static class KbLookup
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(KbLookup));

        /// <summary>Objetos con ese nombre simple en cualquier módulo; 'typeId' null = cualquier tipo.</summary>
        public static List<KBObject> ByName(KBModel model, string name, Guid? typeId = null)
        {
            if (model == null || string.IsNullOrWhiteSpace(name)) return new List<KBObject>();
            try
            {
                return model.Objects.GetByName(null, typeId, name).Where(o => Matches(o, name, typeId)).ToList();
            }
            catch (Exception ex)
            {
                Log.Warn($"[KbLookup] Búsqueda de '{name}' falló, se recorre el modelo: {ex.Message}");
                return model.Objects.GetAll().Where(o => Matches(o, name, typeId)).ToList();
            }
        }

        /// <summary>Objetos de los tipos indicados (nombre de tipo del SDK).</summary>
        public static IEnumerable<KBObject> OfTypes(KBModel model, params string[] typeNames)
        {
            var types = typeNames.Select(KBObjectDescriptor.Get).ToList();
            if (types.Any(t => t == null))
            {
                Log.Warn($"[KbLookup] Tipo sin descriptor entre '{string.Join(", ", typeNames)}', se recorre el modelo.");
                return model.Objects.GetAll().Where(o => typeNames.Contains(o.TypeDescriptor?.Name));
            }
            return types.SelectMany(t => model.Objects.GetAll(t.Id));
        }

        private static bool Matches(KBObject o, string name, Guid? typeId)
            => o != null && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)
               && (typeId == null || o.Type == typeId.Value);
    }
}
