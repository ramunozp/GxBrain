using System;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Objetos que GxBrain crea para su propio trabajo (temporales de validación con prefijo "GxBTmp_").
    /// No son del usuario: ninguna lectura de la KB que llegue al modelo o al usuario debe mostrarlos. Si el
    /// modelo los ve, los toma por restos de un intento anterior y le pregunta al usuario por algo que este no
    /// conoce ni sabe responder. Solo la limpieza interna los pide (con includeInternal).
    /// </summary>
    public static class InternalObjectNames
    {
        /// <summary>Prefijo de los temporales de validación (mismo valor que TempNameBuilder.Prefix).</summary>
        public const string TempPrefix = "GxBTmp_";

        /// <summary>Parámetro oculto de las tools de lectura: true solo para la limpieza interna.</summary>
        public const string IncludeInternalParameter = "includeInternal";

        public static bool IsInternal(string name) =>
            !string.IsNullOrEmpty(name) && name.StartsWith(TempPrefix, StringComparison.OrdinalIgnoreCase);
    }
}
