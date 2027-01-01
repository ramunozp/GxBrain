namespace GxBrain.Core.Tools
{
    /// <summary>Resultado de aplicar el parámetro newRequest de get_context.</summary>
    public enum NewRequestResult
    {
        /// <summary>No cambió nada: no es un pedido nuevo.</summary>
        Unchanged,
        /// <summary>Pedido nuevo: el registro de objetos creados se vació.</summary>
        Cleared,
        /// <summary>Llegó newRequest=true con un plan de fases activo: se ignora.</summary>
        IgnoredPhasesActive
    }

    /// <summary>Límite entre un pedido y el siguiente (ver get_context, parámetro newRequest).</summary>
    public static class NewRequestPolicy
    {
        /// <summary>
        /// Aplica newRequest sobre el registro de objetos creados en el pedido. true solo si el usuario pidió algo
        /// nuevo al terminar el anterior; con un plan de fases activo el pedido sigue, así que se ignora.
        /// </summary>
        public static NewRequestResult Apply(CreatedObjectsRegistry registry, bool newRequest, bool phasesActive)
        {
            if (!newRequest) return NewRequestResult.Unchanged;
            if (phasesActive) return NewRequestResult.IgnoredPhasesActive;
            registry.Clear();
            return NewRequestResult.Cleared;
        }
    }
}
