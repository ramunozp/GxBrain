using System;
using GxBrain.Core.Interfaces;
using GxBrain.Cortex.Context;
using GxBrain.Logging;

namespace GxBrain.Sentinel
{
    /// <summary>
    /// Implementación de <see cref="IKbMemoryAccessor"/> para Sentinel: lee las relaciones de 1er
    /// nivel ya calculadas por <see cref="ContextService"/> (en memoria, sin releer la KB). Se le
    /// pasa un accessor en vez de la instancia directa porque ContextService se crea DESPUÉS de que
    /// Sentinel puede construirse (orden de arranque del Coordinator) — con el accessor siempre se
    /// usa la instancia vigente.
    /// </summary>
    public class KbMemoryAccessor : IKbMemoryAccessor
    {
        private static readonly GxLogger Log = GxLogger.For<KbMemoryAccessor>();

        private readonly Func<ContextService> _contextServiceAccessor;

        public KbMemoryAccessor(Func<ContextService> contextServiceAccessor)
        {
            _contextServiceAccessor = contextServiceAccessor ?? throw new ArgumentNullException(nameof(contextServiceAccessor));
        }

        public string GetFocusContext(string objectName)
        {
            if (string.IsNullOrWhiteSpace(objectName)) return null;
            try
            {
                var ctx = _contextServiceAccessor();
                var relations = ctx?.GetRelations(objectName);
                if (relations == null) return null;

                var children = relations.Children.Count > 0 ? string.Join(", ", relations.Children) : "(ninguno)";
                var parents = relations.Parents.Count > 0 ? string.Join(", ", relations.Parents) : "(ninguno)";

                return "Memoria de KB (acotada — solo relaciones de 1er nivel, NO es la KB completa):\n" +
                       "Objeto en foco: " + objectName + "\n" +
                       "Usa (sale): " + children + "\n" +
                       "Usado por (entra): " + parents;
            }
            catch (Exception ex)
            {
                Log.Warn("[KbMemoryAccessor] GetFocusContext('" + objectName + "'): " + ex.Message);
                return null;
            }
        }
    }
}
