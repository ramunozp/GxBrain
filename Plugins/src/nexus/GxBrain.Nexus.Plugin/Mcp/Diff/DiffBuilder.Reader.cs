using System;
using System.Collections.Generic;
using System.Text;
using GxBrain.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Diff
{
    // Lectura de estado actual (before) via las tools de lectura del SDK.
    public partial class DiffBuilder
    {
        private string ReadPartContent(string partName, string objName, string objType, SessionContext session)
        {
            string readTool, key;
            switch (partName)
            {
                case "SourcePart":             readTool = "get_source_part";    key = "source";    break;
                case "RulesPart":              readTool = "get_rules_part";     key = "rules";     break;
                case "EventsPart":             readTool = "get_events_part";    key = "events";    break;
                case "VariablesPart":          readTool = "get_variables_part"; key = "variables"; break;
                case "ServiceGroupSourcePart": readTool = "get_source_part";    key = "source";    break;
                case "WebFormPart":            readTool = "get_part_content";   key = "content";   break;
                case "MenuPart":               readTool = "get_part_content";   key = "content";   break;
                case "ThemeStylesPart":        readTool = "get_part_content";   key = "content";   break;
                case "ThemeColorsPart":        readTool = "get_part_content";   key = "content";   break;
                case "EXOStructurePart":       readTool = "get_part_content";   key = "content";   break;
                case "DataSelectorStructurePart": readTool = "get_part_content"; key = "content"; break;
                case "UrlRewriteSourcePart":   readTool = "get_part_content";   key = "content";   break;
                case "UserControlScreenTemplatePart": readTool = "get_part_content"; key = "content"; break;
                case "UserControlPropertiesPart":     readTool = "get_part_content"; key = "content"; break;
                default: return string.Empty;
            }
            if (readTool == "get_part_content")
                return InvokeReadWithPart(readTool, objName, objType, partName, key, session);
            return InvokeRead(readTool, objName, objType, key, session);
        }

        private string ReadVariableList(string objName, string objType, SessionContext session)
        {
            var result = _tools.Invoke("get_variables_part", new Dictionary<string, object>
            {
                { "objectName", objName }, { "objectType", objType }
            }, session);

            if (!result.Success || result.Data == null) return string.Empty;
            var jObj  = JObject.Parse(JsonConvert.SerializeObject(result.Data));
            var vars  = jObj["variables"] as JArray;
            if (vars == null) return string.Empty;

            var sb = new StringBuilder();
            foreach (var v in vars)
                sb.AppendLine(FormatVariableLine((string)v["name"], (string)v["dataType"], (string)v["description"]));
            return sb.ToString().TrimEnd();
        }

        // Línea de variable para el diff; incluye la descripción (si hay) para que se vea su cambio.
        private static string FormatVariableLine(string name, string typeStr, string description)
        {
            return string.IsNullOrWhiteSpace(description)
                ? $"&{name} ({typeStr})"
                : $"&{name} ({typeStr}) \"{description}\"";
        }

        // Entrada actual de una variable (name/dataType/description) o null si no se puede leer.
        private JToken ReadVariableEntry(string objName, string objType, string varName, SessionContext session)
        {
            var result = _tools.Invoke("get_variables_part", new Dictionary<string, object>
            {
                { "objectName", objName }, { "objectType", objType }
            }, session);
            if (!result.Success || result.Data == null) return null;
            var vars = JObject.Parse(JsonConvert.SerializeObject(result.Data))["variables"] as JArray;
            if (vars == null) return null;
            foreach (var v in vars)
                if (string.Equals((string)v["name"], varName, StringComparison.OrdinalIgnoreCase)) return v;
            return null;
        }

        private string ReadAttrList(string objName, string objType, SessionContext session)
        {
            var result = _tools.Invoke("get_transaction_attributes", new Dictionary<string, object>
            {
                { "objectName", objName }, { "objectType", objType }
            }, session);

            if (!result.Success || result.Data == null) return string.Empty;
            var jObj  = JObject.Parse(JsonConvert.SerializeObject(result.Data));
            var attrs = jObj["attributes"] as JArray;
            if (attrs == null) return string.Empty;

            var sb = new StringBuilder();
            foreach (var a in attrs)
            {
                var pk = (a["isPrimaryKey"] ?? a["isPK"])?.Value<bool>() == true ? " *" : string.Empty;
                sb.AppendLine($"{a["name"]} ({a["type"] ?? a["dataType"]}){pk}");
            }
            return sb.ToString().TrimEnd();
        }

        private string InvokeReadWithPart(string tool, string objName, string objType, string partName, string key, SessionContext session)
        {
            try
            {
                var pars = new Dictionary<string, object>
                {
                    { "objectName", objName }, { "objectType", objType ?? "" }, { "partName", partName }
                };
                var result = _tools.Invoke(tool, pars, session);
                if (!result.Success || result.Data == null) return string.Empty;
                var jObj = JObject.Parse(JsonConvert.SerializeObject(result.Data));
                return jObj[key]?.ToString() ?? string.Empty;
            }
            catch (Exception ex)
            {
                Log.Warn($"[DiffBuilder] No se pudo leer '{tool}/{partName}': {ex.Message}");
                return string.Empty;
            }
        }

        private string ReadGenericTool(string tool, string objName, string objType, string wrapperKey, string itemKey, SessionContext session, string levelIndex = null)
        {
            try
            {
                var pars = new Dictionary<string, object>
                {
                    { "objectName", objName }, { "objectType", objType ?? "" }
                };
                if (tool == "table_manage_index")
                    pars["action"] = "list";
                if (!string.IsNullOrWhiteSpace(levelIndex))
                    pars["levelIndex"] = levelIndex;
                var result = _tools.Invoke(tool, pars, session);
                if (!result.Success || result.Data == null) return string.Empty;
                var jObj  = JObject.Parse(JsonConvert.SerializeObject(result.Data));
                var items = jObj[wrapperKey] as JArray;
                if (items == null || items.Count == 0) return items != null ? string.Empty : "No disponible";
                var sb = new StringBuilder();
                foreach (var item in items)
                    sb.AppendLine(item[itemKey]?.ToString() ?? "");
                return sb.ToString().TrimEnd();
            }
            catch (Exception ex)
            {
                Log.Warn($"[DiffBuilder] No se pudo leer '{tool}': {ex.Message}");
                return string.Empty;
            }
        }

        private string ReadPropertyValue(string tool, string objName, string objType, string propName, SessionContext session)
        {
            try
            {
                var result = _tools.Invoke(tool, new Dictionary<string, object>
                {
                    { "objectName", objName }, { "objectType", objType ?? "" }
                }, session);
                if (!result.Success || result.Data == null) return null;
                var jObj = JObject.Parse(JsonConvert.SerializeObject(result.Data));
                return PropertyValueLookup.Find(jObj, propName);
            }
            catch (Exception ex)
            {
                Log.Warn($"[DiffBuilder] No se pudo leer propiedad '{propName}': {ex.Message}");
                return null;
            }
        }

        private string InvokeRead(string tool, string objName, string objType, string key, SessionContext session)
        {
            try
            {
                var result = _tools.Invoke(tool, new Dictionary<string, object>
                {
                    { "objectName", objName }, { "objectType", objType }
                }, session);
                if (!result.Success || result.Data == null) return string.Empty;
                var jObj = JObject.Parse(JsonConvert.SerializeObject(result.Data));
                return jObj[key]?.ToString() ?? string.Empty;
            }
            catch (Exception ex)
            {
                Log.Warn($"[DiffBuilder] No se pudo leer '{tool}': {ex.Message}");
                return string.Empty;
            }
        }

        private static string RemoveLineContaining(string text, string substring)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(substring)) return text ?? string.Empty;
            var lines = text.Split('\n');
            var sb = new StringBuilder();
            foreach (var line in lines)
            {
                if (line.IndexOf(substring, StringComparison.OrdinalIgnoreCase) < 0)
                    sb.AppendLine(line.TrimEnd('\r'));
            }
            return sb.ToString().TrimEnd();
        }

        private static string ReplaceLineContaining(string text, string substring, string replacement)
        {
            if (string.IsNullOrEmpty(text)) return replacement ?? string.Empty;
            var lines = text.Split('\n');
            var sb = new StringBuilder();
            bool found = false;
            foreach (var line in lines)
            {
                var clean = line.TrimEnd('\r');
                if (!found && clean.IndexOf(substring, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    sb.AppendLine(replacement);
                    found = true;
                }
                else
                {
                    sb.AppendLine(clean);
                }
            }
            return sb.ToString().TrimEnd();
        }

        private static DiffResult CatalogCreate(string objName, string objType, string description)
        {
            return new DiffResult
            {
                ObjectName    = objName,
                ObjectType    = objType,
                PartName      = "Object",
                ContentBefore = string.Empty,
                ContentAfter  = $"+ {description}",
                HtmlContent   = RenderHtml(objName, objType, "Object", string.Empty, $"+ {description}"),
                HasChanges    = true
            };
        }
    }
}
