using System.Collections.Generic;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>Manifiesto de un diseño importado — fuente de verdad para el LLM.</summary>
    public class DesignManifest
    {
        public string Name { get; set; }
        public string Source { get; set; }
        public string BaseStyle { get; set; }
        public DesignTokenSet Tokens { get; set; }
        public List<DesignClassInfo> Classes { get; set; } = new List<DesignClassInfo>();

        public static DesignManifest Build(string name, string source, string baseStyle, DesignTokenSet tokens)
        {
            return new DesignManifest
            {
                Name = name, Source = source, BaseStyle = baseStyle, Tokens = tokens,
                Classes = DesignCatalog.BuildClasses()
            };
        }

        public string ToJson() => JsonConvert.SerializeObject(this, Formatting.Indented);
        public static DesignManifest FromJson(string json) => JsonConvert.DeserializeObject<DesignManifest>(json);
    }
}
