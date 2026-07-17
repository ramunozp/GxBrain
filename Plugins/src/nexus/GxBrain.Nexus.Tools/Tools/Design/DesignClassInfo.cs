using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>Info resuelta de una clase (para el manifiesto que consume el LLM).</summary>
    public class DesignClassInfo
    {
        public string Name { get; set; }
        public string ControlType { get; set; }
        public string Role { get; set; }
        public string Usage { get; set; }
        public string CssPreview { get; set; }
        public List<string> Variants { get; set; } = new List<string>();
    }
}
