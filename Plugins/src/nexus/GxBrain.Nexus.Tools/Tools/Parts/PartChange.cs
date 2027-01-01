using System;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>Cambio de Rules/Events aplicado en memoria, todavía sin guardar el objeto.</summary>
    internal sealed class PartChange
    {
        public string Error { get; set; }
        public object Payload { get; set; }
        // Devuelve la part a como estaba (si el guardado no se hace).
        public Action Undo { get; set; }

        public static PartChange Failed(string error) => new PartChange { Error = error };
    }
}
