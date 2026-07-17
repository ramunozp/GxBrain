using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    /// <summary>
    /// Lee la KB real y produce los metadatos (<see cref="KbObjectInfo"/>) para armar el contexto.
    /// El contrato vive en cortex; la implementación real vive en nexus (vía GxTools/SDK).
    /// Así la lógica de cortex se testea con un fake, sin depender de GeneXus.
    /// </summary>
    public interface IKbReader
    {
        /// <summary>Todos los objetos de la KB con su tipo, módulo y referencias.</summary>
        IReadOnlyList<KbObjectInfo> ReadAll();
    }
}
