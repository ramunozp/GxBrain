using System;
using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    public enum PhotoKind
    {
        /// <summary>Objetos sostenidos y memorias.</summary>
        World,
        /// <summary>World más la suma de cada tabla hecha por SQL Server.</summary>
        Quick,
        /// <summary>Todo: base fila por fila, todos los objetos, memorias, pestañas y archivos.</summary>
        Full
    }

    /// <summary>Lo que la prueba necesita de la KB. A propósito no existe ninguna forma de confirmar.</summary>
    public interface IRollbackHost
    {
        /// <summary>Transacciones abiertas en este hilo; -1 = no se puede saber.</summary>
        int Depth { get; }

        void Begin();

        /// <summary>Deshace la transacción abierta por <see cref="Begin"/> y las que queden anidadas sobre <paramref name="baseline"/>.</summary>
        void RollbackTo(int baseline);

        /// <summary>Aplica el plan por el mismo motor que apply_plan.</summary>
        /// <param name="blockReason">Se consulta antes de cada tool; con texto, la tool no se ejecuta.</param>
        ExecuteResult Execute(IList<ToolCallEntry> actions, Func<string> blockReason);

        /// <summary>Carga y sostiene las instancias de los objetos del plan (null = todos).</summary>
        object Hold(IList<ToolCallEntry> actions);

        /// <param name="held">Resultado de <see cref="Hold"/>; null = sin objetos (solo Quick).</param>
        KbSnapshot Photo(PhotoKind kind, object held);

        /// <summary>Limpia las cachés de objetos y de normalización. Lanza si no puede.</summary>
        void Cleanup();
    }
}
