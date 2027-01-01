using Artech.Architecture.Common.Objects;

namespace GxBrain.Nexus.Tools.Extensions
{
    /// <summary>Miembros de KBObject que difieren entre los SDK de GeneXus 18 y 16.</summary>
    internal static class KbObjectCompatExtensions
    {
        public static string GetTypeName(this KBObject obj)
        {
#if GX16
            // GX16 no expone KBObject.TypeName.
            return obj.TypeDescriptor?.Name ?? obj.Type.ToString();
#else
            return obj.TypeName;
#endif
        }
    }
}
