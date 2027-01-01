using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Core.Models
{
    /// <summary>Familia de generador/frontend de GeneXus, sin depender del SDK.</summary>
    public enum PlatformKind
    {
        Unknown = 0,
        Web,
        Win,
        SmartDevices,
        Other
    }

    /// <summary>
    /// Plataforma de la KB: generador principal y los demás generadores del modelo activo.
    /// Pura (sin SDK): la arma Nexus.Tools (PlatformContext) a partir del GxModel.
    /// </summary>
    public sealed class PlatformProfile
    {
        public PlatformProfile(PlatformKind primary, IEnumerable<PlatformKind> all = null)
        {
            Primary = primary;
            Secondary = (all ?? Enumerable.Empty<PlatformKind>())
                .Where(k => k != PlatformKind.Unknown && k != primary)
                .Distinct()
                .ToList();
        }

        /// <summary>Generador principal (el del ambiente activo de la KB).</summary>
        public PlatformKind Primary { get; }

        /// <summary>Otros generadores configurados en la KB, distintos del principal.</summary>
        public IReadOnlyList<PlatformKind> Secondary { get; }

        /// <summary>Nombre legible de una familia, para texto de contexto.</summary>
        public static string NameOf(PlatformKind kind)
        {
            switch (kind)
            {
                case PlatformKind.Web: return "Web";
                case PlatformKind.Win: return "Win";
                case PlatformKind.SmartDevices: return "Smart Devices";
                case PlatformKind.Other: return "otra plataforma";
                default: return "no detectada";
            }
        }
    }
}
