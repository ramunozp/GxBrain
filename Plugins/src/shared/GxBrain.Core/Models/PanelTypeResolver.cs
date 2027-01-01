using System.Linq;

namespace GxBrain.Core.Models
{
    /// <summary>Resultado de resolver el alias "Panel": tipo real a crear y el motivo para informarlo.</summary>
    public sealed class PanelResolution
    {
        public PanelResolution(string typeName, string reason)
        {
            TypeName = typeName;
            Reason = reason;
        }

        /// <summary>Tipo de objeto GeneXus que se crea: WebPanel, WorkPanel o SDPanel.</summary>
        public string TypeName { get; }

        /// <summary>Motivo en texto, para el resultado de la tool y el contexto de Claude.</summary>
        public string Reason { get; }
    }

    /// <summary>
    /// Traduce el alias "Panel" al tipo de panel de la plataforma de la KB. Los tipos explícitos
    /// (WebPanel, WorkPanel, SDPanel) nunca pasan por aquí: se devuelven tal cual.
    /// </summary>
    public static class PanelTypeResolver
    {
        public const string Alias = "Panel";
        public const string WebPanel = "WebPanel";
        public const string WorkPanel = "WorkPanel";
        public const string SdPanel = "SDPanel";

        /// <summary>Resuelve el tipo de panel según el generador principal. Sin perfil, conserva Work Panel.</summary>
        public static PanelResolution Resolve(PlatformProfile profile)
        {
            if (profile == null || profile.Primary == PlatformKind.Unknown)
                return new PanelResolution(WorkPanel,
                    "no se detectó la plataforma de la KB; se usa Work Panel");

            string several = profile.Secondary.Count == 0
                ? ""
                : " (también configurada: " + string.Join(", ", profile.Secondary.Select(PlatformProfile.NameOf)) + ")";

            switch (profile.Primary)
            {
                case PlatformKind.Web:
                    return new PanelResolution(WebPanel,
                        "el generador principal de la KB es Web" + several);
                case PlatformKind.Win:
                    return new PanelResolution(WorkPanel,
                        "el generador principal de la KB es Win" + several);
                case PlatformKind.SmartDevices:
                    return new PanelResolution(SdPanel,
                        "el generador principal de la KB es Smart Devices (Panel SD)" + several);
                default:
                    return new PanelResolution(WorkPanel,
                        "el generador principal de la KB (" + PlatformProfile.NameOf(profile.Primary) +
                        ") no tiene panel propio; se usa Work Panel" + several);
            }
        }

        /// <summary>
        /// Si <paramref name="requestedType"/> es el alias "Panel", devuelve el tipo resuelto y su motivo;
        /// cualquier otro tipo se devuelve sin cambios y con motivo null.
        /// </summary>
        public static string ResolveRequested(string requestedType, PlatformProfile profile, out string reason)
        {
            reason = null;
            if (!string.Equals(requestedType, Alias, System.StringComparison.OrdinalIgnoreCase))
                return requestedType;
            var resolution = Resolve(profile);
            reason = resolution.Reason;
            return resolution.TypeName;
        }

        /// <summary>
        /// Línea de contexto para Claude (chat, get_context y skill): plataforma de la KB y a qué tipo
        /// apunta la palabra "panel". Null si no hay perfil.
        /// </summary>
        public static string Describe(PlatformProfile profile)
        {
            if (profile == null) return null;
            var resolution = Resolve(profile);
            var sb = new System.Text.StringBuilder();
            sb.Append("Plataforma de la KB: ").Append(PlatformProfile.NameOf(profile.Primary)).Append(" (principal)");
            if (profile.Secondary.Count > 0)
                sb.Append("; también: ").Append(string.Join(", ", profile.Secondary.Select(PlatformProfile.NameOf)));
            sb.Append(". 'panel' sin más detalle = ").Append(Label(resolution.TypeName))
              .Append(" (").Append(resolution.TypeName).Append("); crear con objectType \"Panel\" usa ")
              .Append(resolution.TypeName).Append(".");
            return sb.ToString();
        }

        /// <summary>Nombre que usa GeneXus para el tipo, en texto.</summary>
        public static string Label(string typeName)
        {
            switch (typeName)
            {
                case WebPanel: return "Web Panel";
                case SdPanel: return "Panel SD";
                default: return "Work Panel";
            }
        }
    }
}
