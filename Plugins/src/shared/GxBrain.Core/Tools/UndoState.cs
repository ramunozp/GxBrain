using System;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>Parámetros internos con los que el motor de ejecución pide y repone el estado previo a una escritura.</summary>
    public static class UndoParameters
    {
        /// <summary>true = la tool no escribe: devuelve un <see cref="UndoState"/> con lo que hay antes.</summary>
        public const string Capture = "captureState";

        /// <summary>Un <see cref="UndoState"/> capturado antes: la tool repone esos valores.</summary>
        public const string Restore = "restoreState";
    }

    /// <summary>Estado previo de lo que una tool está por cambiar.</summary>
    public sealed class UndoState
    {
        public UndoState(Func<ToolResult> restore)
        {
            Restore = restore ?? throw new ArgumentNullException(nameof(restore));
        }

        /// <summary>Repone y guarda lo capturado; si ya está igual, no escribe.</summary>
        public Func<ToolResult> Restore { get; }
    }
}
