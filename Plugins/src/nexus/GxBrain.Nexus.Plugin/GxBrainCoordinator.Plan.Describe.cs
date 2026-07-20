using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Localization;
using GxBrain.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    // Descripción/serialización de acciones de un plan para mostrar al usuario — ver
    // GxBrainCoordinator.Plan.cs para el flujo de validate_plan/apply_plan que las usa.
    public partial class GxBrainCoordinator
    {
        private string DescribeAction(ToolCallEntry a)
        {
            var friendly = DescribeActionFriendly(a);
            if (friendly != null) return friendly;
            var on   = string.Empty;
            var extra = string.Empty;
            if (a?.Parameters != null)
            {
                if (a.Parameters.TryGetValue("objectType", out var t) && t != null) on += t + ":";
                if (a.Parameters.TryGetValue("objectName", out var n) && n != null) on += n.ToString();

                if (a.Parameters.TryGetValue("partName", out var p) && p != null)
                    extra = " (" + Msg.PartLabel(_language, p.ToString()) + ")";
                else if (a.Parameters.TryGetValue("eventName", out var e) && e != null) extra = Msg.EventLabel(_language, e);
                else if (a.Parameters.TryGetValue("variableName", out var v) && v != null) extra = " (&" + v + ")";
                else if (a.Parameters.TryGetValue("attributeName", out var at) && at != null) extra = " (" + at + ")";
            }
            return (Msg.GenericActionLabel(_language) + " " + on + extra).Trim();
        }

        private string DescribeActionFriendly(ToolCallEntry a)
        {
            if (a?.Parameters == null) return null;
            if (_toolsWrapper != null)
            {
                var tool = _toolsWrapper.GetTool(a.Tool);
                if (tool != null)
                    return tool.DescribeAction(a.Parameters);
            }
            if (a.Parameters.TryGetValue("objectName", out var on) && on != null)
                return Msg.ModifyObjectLabel(_language, on.ToString());
            return Msg.GenericActionLabel(_language);
        }

        private string SerializePlanActions(List<ToolCallEntry> actions)
        {
            if (actions == null || actions.Count == 0) return null;

            foreach (var a in actions)
            {
                if (a?.Parameters != null && !a.Parameters.ContainsKey("objectType"))
                {
                    var tool = _toolsWrapper?.GetTool(a.Tool);
                    var types = tool?.ApplicableTypes;
                    if (types != null && types.Count == 1)
                        a.Parameters["objectType"] = types[0];
                }
            }

            var enriched = actions.Select(a => new
            {
                tool = a.Tool,
                parameters = a.Parameters,
                displaySummary = DescribeActionFriendly(a)
            }).ToList();
            return JsonConvert.SerializeObject(enriched, Formatting.None);
        }

        private static string ResultMessage(ToolResult r)
        {
            try { return (string)JObject.Parse(JsonConvert.SerializeObject(r.Data))["message"]; }
            catch { return null; }
        }
    }
}
