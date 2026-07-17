using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Design.Import
{
    /// <summary>Nodo de menú: título + icono FA + hijos (submenú).</summary>
    public class MenuNode
    {
        public string Title { get; set; }
        public string Icon { get; set; }
        public List<MenuNode> Children { get; set; } = new List<MenuNode>();
    }
}
