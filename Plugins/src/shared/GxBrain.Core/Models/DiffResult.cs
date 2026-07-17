namespace GxBrain.Core.Models
{
    public class DiffResult
    {
        public string ObjectName { get; set; }
        public string ObjectType { get; set; }
        public string PartName { get; set; }     // "Source", "Rules", "Events", "Variables", "Table"
        public string ContentBefore { get; set; }
        public string ContentAfter { get; set; }
        public string HtmlContent { get; set; }
        public bool HasChanges { get; set; }
    }
}
