using System.Collections.Generic;
using System.Text;

namespace GxBrain.Nexus.Tools.Tools.Design.Import
{
    /// <summary>
    /// Genera el source del DataProvider del sidebar (GxBrain_SidebarItemsDP) desde el menú
    /// jerárquico extraído del template. Formato del XPZ real: GxBrain_SidebarItems {
    /// SidebarItem { id, title, icon, target, hasSubItems [, SidebarSubItems { SubItem {...} }] } }.
    /// </summary>
    public static class SidebarSource
    {
        public static string Build(IList<MenuNode> menu)
        {
            var sb = new StringBuilder();
            sb.AppendLine("GxBrain_SidebarItems");
            sb.AppendLine("{");
            int i = 1;
            foreach (var node in menu)
            {
                EmitItem(sb, node, i.ToString(), 1);
                i++;
            }
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void EmitItem(StringBuilder sb, MenuNode node, string id, int level)
        {
            string ind = new string(' ', level * 4);
            bool hasSub = node.Children != null && node.Children.Count > 0;
            sb.AppendLine($"{ind}SidebarItem");
            sb.AppendLine($"{ind}{{");
            sb.AppendLine($"{ind}    id = '{id}'");
            sb.AppendLine($"{ind}    title = '{Esc(node.Title)}'");
            sb.AppendLine($"{ind}    icon = \"{node.Icon ?? "fas fa-circle"}\"");
            sb.AppendLine($"{ind}    target = '#'");
            sb.AppendLine($"{ind}    hasSubItems = {(hasSub ? "true" : "false")}");
            if (hasSub)
            {
                sb.AppendLine($"{ind}    SidebarSubItems");
                sb.AppendLine($"{ind}    {{");
                int j = 1;
                foreach (var child in node.Children)
                {
                    sb.AppendLine($"{ind}        SubItem");
                    sb.AppendLine($"{ind}        {{");
                    sb.AppendLine($"{ind}            id = '{id}{j}'");
                    sb.AppendLine($"{ind}            title = '{Esc(child.Title)}'");
                    sb.AppendLine($"{ind}            target = '#'");
                    sb.AppendLine($"{ind}            hasSubItems = false");
                    sb.AppendLine($"{ind}        }}");
                    j++;
                }
                sb.AppendLine($"{ind}    }}");
            }
            sb.AppendLine($"{ind}}}");
        }

        private static string Esc(string s) => (s ?? string.Empty).Replace("'", " ");
    }
}
