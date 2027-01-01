using System;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>Cambio de un atributo aplicado en memoria, pendiente de guardar la Transaction.</summary>
    internal sealed class AttributeChange
    {
        public string Error { get; set; }
        public object Payload { get; set; }
        public string LogMessage { get; set; }

        /// <summary>Atributo global que este cambio creó y grabó (null si ya existía).</summary>
        public Artech.Genexus.Common.Objects.Attribute CreatedGlobal { get; set; }

        /// <summary>Saca de la estructura en memoria lo agregado (null si no agregó nada).</summary>
        public Action RemoveFromLevel { get; set; }

        /// <summary>
        /// Devuelve a sus valores previos (y regraba) un atributo global que ya existía y este cambio
        /// modificó (null si no modificó ninguno). Aplica aunque la Transaction sea nueva.
        /// </summary>
        public Action RestoreGlobal { get; set; }

        public static AttributeChange Failed(string error) => new AttributeChange { Error = error };
    }
}
