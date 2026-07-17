using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;

namespace GxBrain.Nexus.Tools.Extensions
{
    public static class KbObjectExtensions
    {
        public static GxObjectDescriptor ToDescriptor(this KBObject obj)
        {
            return new GxObjectDescriptor
            {
                Name        = obj.Name,
                Type        = obj.TypeDescriptor?.Name ?? obj.Type.ToString(),
                Description = obj.Description
            };
        }
    }
}
