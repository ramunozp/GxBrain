using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Diff
{
    /// <summary>
    /// Construye el diff antes/después por part para las actions de MODIFY/DELETE.
    /// Lee el estado actual con las tools de lectura y calcula el estado propuesto a partir
    /// de los parámetros de cada action. Genera HTML (verde=agregado, rojo=eliminado).
    /// </summary>
    public class DiffBuilder : IDiffBuilder
    {
        private static readonly GxLogger Log = GxLogger.For<DiffBuilder>();

        private readonly IGxToolsWrapper _tools;

        public DiffBuilder(IGxToolsWrapper tools)
        {
            _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        }

        public IEnumerable<DiffResult> Build(SessionContext session, IEnumerable<ToolCallEntry> actions)
        {
            var diffs       = new List<DiffResult>();
            var accumulated = new Dictionary<string, string>(); // "objType:objName:partName" → ContentAfter

            foreach (var action in actions)
            {
                var partName = ResolvePartName(action);
                var objName  = GetParam(action, "objectName") ?? "";
                var objType  = GetParam(action, "objectType") ?? "";
                var key      = objType + ":" + objName + ":" + (partName ?? "");

                // Usar el estado acumulado como "before" si ya procesamos esta part
                string customBefore = null;
                int existingIdx = -1;
                if (accumulated.TryGetValue(key, out var prevAfter))
                {
                    customBefore = prevAfter;
                    existingIdx  = diffs.FindIndex(d => d.ObjectName == objName && d.ObjectType == objType && d.PartName == partName);
                }

                var diff = BuildForAction(action, session, customBefore);
                if (diff == null) continue;

                if (existingIdx >= 0)
                {
                    // Actualizar el diff existente: ContentBefore se mantiene (KB original),
                    // ContentAfter se reemplaza con el nuevo estado acumulado
                    diffs[existingIdx].ContentAfter = diff.ContentAfter;
                }
                else
                {
                    diffs.Add(diff);
                }
                accumulated[key] = diff.ContentAfter;
            }
            return diffs;
        }

        private static string ResolvePartName(ToolCallEntry action)
        {
            switch (action.Tool)
            {
                case "set_part_content":          return GetParam(action, "partName");
                case "add_rule":
                case "remove_rule":
                case "update_rule":               return "RulesPart";
                case "add_event":
                case "remove_event":
                case "update_event":              return "EventsPart";
                case "add_variable":
                case "remove_variable":
                case "update_variable":
                case "add_sdt_variable":          return "VariablesPart";
                case "add_transaction_level":     return "TransactionLevels";
                case "add_transaction_attribute":
                case "remove_transaction_attribute": return "TablePart";
                case "table_manage_index":        return "TablePart";
                case "update_object_property":    return "Properties";
                case "create_object":             return null;
                default:                          return GetParam(action, "partName");
            }
        }

        private DiffResult BuildForAction(ToolCallEntry action, SessionContext session, string customBefore = null)
        {
            var objName = GetParam(action, "objectName");
            var objType = GetParam(action, "objectType");

            switch (action.Tool)
            {
                case "set_part_content":
                {
                    var partName = GetParam(action, "partName");
                    var after    = GetParam(action, "content") ?? string.Empty;
                    var before   = ReadPartContent(partName, objName, objType, session);
                    Log.Debug($"[DiffBuilder] set_part_content part={partName} BEFORE=|{before}| AFTER=|{after}|");
                    return MakeDiff(objName, objType, partName, before, after);
                }
                case "add_rule":
                {
                    var rule   = GetParam(action, "rule") ?? string.Empty;
                    var before = customBefore ?? ReadPartContent("RulesPart", objName, objType, session);
                    var after  = (before.TrimEnd()) + "\n" + rule;
                    return MakeDiff(objName, objType, "RulesPart", before, after);
                }
                case "add_event":
                {
                    var evtName = GetParam(action, "eventName") ?? string.Empty;
                    var code    = GetParam(action, "eventCode")  ?? string.Empty;
                    var before  = customBefore ?? ReadPartContent("EventsPart", objName, objType, session);
                    var evtLbl  = IsBuiltinEvent(evtName) ? evtName : $"'{evtName}'";
                    var after   = before.TrimEnd() + $"\nEvent {evtLbl}\n{code}\nEndEvent\n";
                    return MakeDiff(objName, objType, "EventsPart", before, after);
                }
                case "add_variable":
                {
                    var varName  = GetParam(action, "variableName") ?? string.Empty;
                    var dataType = GetParam(action, "dataType")     ?? string.Empty;
                    var length   = GetParam(action, "length");
                    var typeStr  = !string.IsNullOrEmpty(length) && int.TryParse(length, out var li) && li > 0
                        ? $"{dataType}({length})" : dataType;
                    var afterLine = $"&{varName} ({typeStr})";
                    var before    = customBefore ?? ReadVariableList(objName, objType, session);
                    var after     = before.Length == 0 ? afterLine : before + "\n" + afterLine;
                    return MakeDiff(objName, objType, "VariablesPart", before, after);
                }
                case "add_sdt_variable":
                {
                    var varName  = GetParam(action, "variableName") ?? string.Empty;
                    var sdtName  = GetParam(action, "sdtName") ?? string.Empty;
                    var isColl   = GetParam(action, "isCollection");
                    var collStr  = string.Equals(isColl, "true", StringComparison.OrdinalIgnoreCase) ? " [Collection]" : "";
                    var afterLine = $"&{varName} (SDT:{sdtName}{collStr})";
                    var before    = customBefore ?? ReadVariableList(objName, objType, session);
                    var after     = before.Length == 0 ? afterLine : before + "\n" + afterLine;
                    return MakeDiff(objName, objType, "VariablesPart", before, after);
                }
                case "remove_variable":
                {
                    var varName = GetParam(action, "variableName") ?? string.Empty;
                    var before  = ReadVariableList(objName, objType, session);
                    var after   = RemoveLineContaining(before, "&" + varName);
                    return MakeDiff(objName, objType, "VariablesPart", before, after);
                }
                case "update_variable":
                {
                    var varName  = GetParam(action, "variableName") ?? string.Empty;
                    var dataType = GetParam(action, "dataType")     ?? string.Empty;
                    var length   = GetParam(action, "length");
                    var typeStr  = !string.IsNullOrEmpty(length) && int.TryParse(length, out var ulen) && ulen > 0
                        ? $"{dataType}({length})" : dataType;
                    var newLine  = $"&{varName} ({typeStr})";
                    var before   = ReadVariableList(objName, objType, session);
                    var after    = ReplaceLineContaining(before, "&" + varName, newLine);
                    return MakeDiff(objName, objType, "VariablesPart", before, after);
                }
                case "update_object_property":
                {
                    var propName = GetParam(action, "propertyName") ?? string.Empty;
                    var propVal  = GetParam(action, "propertyValue") ?? string.Empty;
                    var before   = ReadPropertyValue("get_object_properties", objName, objType, propName, session);
                    return MakeDiff(objName, objType, "Properties", before ?? "(sin valor)", propVal);
                }
                case "add_transaction_level":
                {
                    var levelName = GetParam(action, "levelName") ?? string.Empty;
                    var keyAttr   = GetParam(action, "keyAttributeName") ?? string.Empty;
                    var before    = ReadGenericTool("get_transaction_levels", objName, objType, "levels", "levels", session) ?? string.Empty;
                    var afterLine = $"+ Nivel {levelName} (clave: {keyAttr})";
                    var after     = before.Length == 0 ? afterLine : before + "\n" + afterLine;
                    return MakeDiff(objName, objType, "TransactionLevels", before, after);
                }
                case "add_transaction_attribute":
                {
                    var attrName = GetParam(action, "attributeName") ?? string.Empty;
                    var dataType = GetParam(action, "dataType")      ?? string.Empty;
                    var before   = ReadAttrList(objName, objType, session);
                    var after    = before.TrimEnd() + $"\n+ {attrName} ({dataType})";
                    return MakeDiff(objName, objType, "TablePart", before, after);
                }
                case "table_manage_index":
                {
                    var act       = GetParam(action, "action") ?? "list";
                    var indexName = GetParam(action, "indexName") ?? string.Empty;
                    var columns   = GetParam(action, "columns") ?? string.Empty;
                    var isUnique  = GetParam(action, "isUnique");
                    var before    = ReadGenericTool("table_manage_index", objName, objType, "indexes", "indexes", session) ?? string.Empty;
                    if (string.Equals(act, "create", StringComparison.OrdinalIgnoreCase))
                    {
                        var uniq = string.Equals(isUnique, "true", StringComparison.OrdinalIgnoreCase) ? " UNIQUE" : "";
                        var afterLine = $"+ {indexName} ({columns}){uniq}";
                        var after = before.Length == 0 ? afterLine : before + "\n" + afterLine;
                        return MakeDiff(objName, objType, "TableIndexes", before, after);
                    }
                    else if (string.Equals(act, "drop", StringComparison.OrdinalIgnoreCase))
                    {
                        var after = RemoveLineContaining(before, indexName);
                        return MakeDiff(objName, objType, "TableIndexes", before, after);
                    }
                    return null;
                }
                case "rename_object":
                {
                    var newObjName = GetParam(action, "newObjectName") ?? string.Empty;
                    return MakeDiff(objName, objType, "Object",
                        $"{objType}:{objName}",
                        $"{objType}:{newObjName}");
                }
                case "move_object_to_folder":
                {
                    var targetFolder = GetParam(action, "targetFolder") ?? string.Empty;
                    var current      = ReadPropertyValue("get_object_properties", objName, objType, "module", session) ?? "(raíz)";
                    return MakeDiff(objName, objType, "Folder",
                        current,
                        targetFolder);
                }
                case "delete_object":
                    return new DiffResult
                    {
                        ObjectName    = objName,
                        ObjectType    = objType,
                        PartName      = "Object",
                        ContentBefore = $"{objType}:{objName}",
                        ContentAfter  = string.Empty,
                        HtmlContent   = RenderHtml(objName, objType, "Object", $"{objType}:{objName}", string.Empty),
                        HasChanges    = true
                    };
                case "add_sdt_item":
                {
                    var itemName      = GetParam(action, "itemName")      ?? string.Empty;
                    var dataType      = GetParam(action, "dataType")      ?? string.Empty;
                    var basedOnDomain = GetParam(action, "basedOnDomain") ?? string.Empty;
                    var basedOnSdt    = GetParam(action, "basedOnSdt")    ?? string.Empty;
                    var isColl        = GetParam(action, "isCollection");
                    var collStr       = string.Equals(isColl, "true", StringComparison.OrdinalIgnoreCase) ? " [Collection]" : "";
                    var typeStr       = !string.IsNullOrWhiteSpace(basedOnSdt) ? basedOnSdt
                                      : !string.IsNullOrWhiteSpace(basedOnDomain) ? basedOnDomain
                                      : dataType;
                    var before        = ReadGenericTool("get_sdt_items", objName, objType, "items", "items", session) ?? string.Empty;
                    var afterLine     = $"+ {itemName} ({typeStr}){collStr}";
                    var after         = before.Length == 0 ? afterLine : before + "\n" + afterLine;
                    return MakeDiff(objName, objType, "SDTPart", before, after);
                }
                case "set_webform_content":
                {
                    var content = GetParam(action, "content") ?? string.Empty;
                    var before  = ReadPartContent("WebFormPart", objName, objType, session);
                    return MakeDiff(objName, objType, "WebFormPart", before, content);
                }
                case "add_external_method":
                {
                    var methodName  = GetParam(action, "methodName")  ?? string.Empty;
                    var returnType  = GetParam(action, "returnType")  ?? "void";
                    var before      = ReadPartContent("EXOStructurePart", objName, objType, session);
                    var afterLine   = $"+ {methodName}(...): {returnType}";
                    var after       = before.Length == 0 ? afterLine : before + "\n" + afterLine;
                    return MakeDiff(objName, objType, "EXOStructurePart", before, after);
                }
                case "add_menu_option":
                {
                    var description  = GetParam(action, "description") ?? string.Empty;
                    var targetObject = GetParam(action, "targetObject") ?? string.Empty;
                    var before       = ReadPartContent("MenuPart", objName, objType, session);
                    var afterLine    = $"+ {description} → {targetObject}";
                    var after        = before.Length == 0 ? afterLine : before + "\n" + afterLine;
                    return MakeDiff(objName, objType, "MenuPart", before, after);
                }
                case "add_dataselector_condition":
                {
                    var condition       = GetParam(action, "condition") ?? string.Empty;
                    var definedByAttr   = GetParam(action, "definedByAttribute");
                    var before          = ReadPartContent("DataSelectorStructurePart", objName, objType, session);
                    var afterLine       = !string.IsNullOrEmpty(definedByAttr)
                        ? $"+ DefinedBy: {definedByAttr}, condition: {condition}"
                        : $"+ {condition}";
                    var after           = before.Length == 0 ? afterLine : before + "\n" + afterLine;
                    return MakeDiff(objName, objType, "DataSelectorStructurePart", before, after);
                }
                case "add_theme_style":
                {
                    var css    = GetParam(action, "css") ?? string.Empty;
                    var before = ReadPartContent("ThemeStylesPart", objName, objType, session);
                    var after  = before.Length == 0 ? css : before + "\n" + css;
                    return MakeDiff(objName, objType, "ThemeStylesPart", before, after);
                }
                case "add_theme_color":
                {
                    var colorName = GetParam(action, "colorName") ?? string.Empty;
                    var colorHex  = GetParam(action, "colorHex")  ?? string.Empty;
                    var before    = ReadPartContent("ThemeColorsPart", objName, objType, session);
                    var afterLine = $"+ {colorName} ({colorHex})";
                    var after     = before.Length == 0 ? afterLine : before + "\n" + afterLine;
                    return MakeDiff(objName, objType, "ThemeColorsPart", before, after);
                }
                case "add_urlrewrite_rule":
                {
                    var friendlyName = GetParam(action, "friendlyName") ?? string.Empty;
                    var targetObject = GetParam(action, "targetObject") ?? string.Empty;
                    var before       = ReadPartContent("UrlRewriteSourcePart", objName, objType, session);
                    var afterLine    = $"+ {friendlyName} → {targetObject}";
                    var after        = before.Length == 0 ? afterLine : before + "\n" + afterLine;
                    return MakeDiff(objName, objType, "UrlRewriteSourcePart", before, after);
                }
                case "set_usercontrol_source":
                {
                    var screenTemplate = GetParam(action, "screenTemplate");
                    var propertiesXml  = GetParam(action, "propertiesXml");
                    string before = "", after = "", partName = "UserControlSource";
                    if (screenTemplate != null)
                    {
                        before = ReadPartContent("UserControlScreenTemplatePart", objName, objType, session);
                        after  = screenTemplate;
                        partName = "UserControlScreenTemplatePart";
                    }
                    else if (propertiesXml != null)
                    {
                        before = ReadPartContent("UserControlPropertiesPart", objName, objType, session);
                        after  = propertiesXml;
                        partName = "UserControlPropertiesPart";
                    }
                    return MakeDiff(objName, objType, partName, before, after);
                }
                case "create_datastore":
                {
                    var name     = GetParam(action, "name")     ?? objName ?? "";
                    var server   = GetParam(action, "serverName") ?? "";
                    var database = GetParam(action, "databaseName") ?? "";
                    return new DiffResult
                    {
                        ObjectName    = name,
                        ObjectType    = "DataStore",
                        PartName      = "DataStore",
                        ContentBefore = string.Empty,
                        ContentAfter  = $"+ DataStore {name} ({server}/{database})",
                        HtmlContent   = RenderHtml(name, "DataStore", "DataStore", string.Empty, $"+ DataStore {name} ({server}/{database})"),
                        HasChanges    = true
                    };
                }
                case "create_design":
                {
                    var name = GetParam(action, "name") ?? objName ?? "";
                    return CatalogCreate(name, "DesignSystem", $"DesignSystem {name}");
                }
                case "apply_design":
                {
                    var dsoName    = GetParam(action, "dsoName") ?? "";
                    var masterName = GetParam(action, "masterName") ?? "";
                    var before     = "KB Model";
                    var afterLines = new StringBuilder();
                    if (!string.IsNullOrEmpty(dsoName)) afterLines.AppendLine($"+ Theme → {dsoName}");
                    if (!string.IsNullOrEmpty(masterName)) afterLines.AppendLine($"+ MasterPage → {masterName}");
                    var after = afterLines.ToString().TrimEnd();
                    return MakeDiff("Global", "Model", "ModelProperties", before, after);
                }
                case "create_home":
                {
                    var homeName = GetParam(action, "homeName") ?? objName ?? "Home";
                    return CatalogCreate(homeName, "WebPanel", $"WebPanel {homeName}");
                }
                case "create_masterpage":
                    return CatalogCreate(objName ?? "MasterPage", "WebPanel", "WebPanel MasterPage");
                case "cleanup_design":
                    return new DiffResult
                    {
                        ObjectName    = "Design",
                        ObjectType    = "Cleanup",
                        PartName      = "Cleanup",
                        ContentBefore = "DSOs + Homes",
                        ContentAfter  = string.Empty,
                        HtmlContent   = RenderHtml("Design", "Cleanup", "Cleanup", "DSOs + Homes", string.Empty),
                        HasChanges    = true
                    };
                case "import_template":
                {
                    var url = GetParam(action, "url") ?? "";
                    return CatalogCreate(objName ?? "Template", "Import", $"Import template from {url}");
                }
                case "import_xpz":
                {
                    var filePath = GetParam(action, "filePath") ?? "";
                    return CatalogCreate(objName ?? "XPZ", "Import", $"Import XPZ: {filePath}");
                }
                case "restore_object":
                    return CatalogCreate(objName, objType ?? "Object", $"Restaurar {objType}:{objName}");
                case "empty_recycle_bin":
                    return new DiffResult
                    {
                        ObjectName    = "Papelera",
                        ObjectType    = "RecycleBin",
                        PartName      = "RecycleBin",
                        ContentBefore = "Papelera con objetos",
                        ContentAfter  = string.Empty,
                        HtmlContent   = RenderHtml("Papelera", "RecycleBin", "RecycleBin", "Papelera con objetos", string.Empty),
                        HasChanges    = true
                    };
                case "create_object":
                    return new DiffResult
                    {
                        ObjectName    = objName,
                        ObjectType    = objType,
                        PartName      = "Object",
                        ContentBefore = string.Empty,
                        ContentAfter  = $"+ {objType}:{objName}",
                        HtmlContent   = RenderHtml(objName, objType, "Object", string.Empty, $"+ {objType}:{objName}"),
                        HasChanges    = true
                    };
                default:
                    return null;
            }
        }

        // ── Lectura de estado actual ──────────────────────────────────────────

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
                sb.AppendLine($"&{v["name"]} ({v["dataType"]})");
            return sb.ToString().TrimEnd();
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
                var pk = a["isPK"]?.Value<bool>() == true ? " *" : string.Empty;
                sb.AppendLine($"{a["name"]} ({a["dataType"]}){pk}");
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

        private string ReadGenericTool(string tool, string objName, string objType, string wrapperKey, string itemKey, SessionContext session)
        {
            try
            {
                var pars = new Dictionary<string, object>
                {
                    { "objectName", objName }, { "objectType", objType ?? "" }
                };
                if (tool == "table_manage_index")
                    pars["action"] = "list";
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
                return jObj[propName]?.ToString();
            }
            catch (Exception ex)
            {
                Log.Warn($"[DiffBuilder] No se pudo leer propiedad '{propName}': {ex.Message}");
                return null;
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

        // ── Diff + HTML ───────────────────────────────────────────────────────

        private static DiffResult MakeDiff(string objName, string objType, string partName,
            string before, string after)
        {
            return new DiffResult
            {
                ObjectName    = objName,
                ObjectType    = objType,
                PartName      = partName,
                ContentBefore = before ?? string.Empty,
                ContentAfter  = after  ?? string.Empty,
                HtmlContent   = RenderHtml(objName, objType, partName, before ?? string.Empty, after ?? string.Empty),
                HasChanges    = before != after
            };
        }

        public static System.Collections.Generic.List<DiffResult> MergeByObject(System.Collections.Generic.IEnumerable<DiffResult> diffs)
        {
            var outList = new System.Collections.Generic.List<DiffResult>();
            if (diffs == null) return outList;

            foreach (var objGroup in diffs.GroupBy(d => (d.ObjectType ?? "") + ":" + (d.ObjectName ?? "")))
            {
                var objItems = objGroup.ToList();
                if (objItems.Count == 1)
                {
                    outList.Add(objItems[0]);
                }
                else
                {
                    var objFirst = objItems[0];
                    var objectKey = objFirst.ObjectName;
                    var sbB = new StringBuilder();
                    var sbA = new StringBuilder();
                    foreach (var partGroup in objItems.GroupBy(i => i.PartName ?? ""))
                    {
                        var first = partGroup.First();
                        var last  = partGroup.Last();
                        var name = string.IsNullOrEmpty(first.PartName) ? "contenido" : first.PartName;
                        var header = "\u2500\u2500 " + name + " \u2500\u2500";
                        sbB.Append(header).Append('\n').Append(first.ContentBefore ?? "").Append("\n\n");
                        sbA.Append(header).Append('\n').Append(last.ContentAfter ?? "").Append("\n\n");
                    }
                    outList.Add(new DiffResult
                    {
                        ObjectName    = objFirst.ObjectName,
                        ObjectType    = objFirst.ObjectType,
                        PartName      = objectKey,
                        ContentBefore = sbB.ToString().TrimEnd(),
                        ContentAfter  = sbA.ToString().TrimEnd(),
                        HasChanges    = true
                    });
                }
            }
            return outList;
        }

        internal static string RenderHtml(string objName, string objType, string partName,
            string before, string after)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<div class=\"gx-diff\" style=\"font-family:monospace;font-size:13px;\">");
            sb.AppendLine($"  <div style=\"background:#1e1e1e;color:#ccc;padding:4px 8px;\"><b>{HtmlEncode(objType)}:{HtmlEncode(objName)}</b> — {HtmlEncode(partName)}</div>");
            sb.AppendLine("  <pre style=\"margin:0;padding:8px;background:#111;color:#ddd;overflow-x:auto;\">");

            foreach (var (op, line) in ComputeDiff(before, after))
            {
                string color  = op == '+' ? "#4ec9b0" : op == '-' ? "#f44747" : "#888";
                string prefix = op == ' ' ? "  " : $"{op} ";
                sb.AppendLine($"<span style=\"color:{color}\">{prefix}{HtmlEncode(line)}</span>");
            }

            sb.AppendLine("  </pre>");
            sb.AppendLine("</div>");
            return sb.ToString();
        }

        internal static List<(char op, string line)> ComputeDiff(string before, string after)
        {
            var bLines = SplitLines(before);
            var aLines = SplitLines(after);
            int m = bLines.Count, n = aLines.Count;

            var dp = new int[m + 1, n + 1];
            for (int i = m - 1; i >= 0; i--)
                for (int j = n - 1; j >= 0; j--)
                    dp[i, j] = bLines[i] == aLines[j]
                        ? dp[i + 1, j + 1] + 1
                        : Math.Max(dp[i + 1, j], dp[i, j + 1]);

            var result = new List<(char, string)>();
            int bi = 0, ai = 0;
            while (bi < m || ai < n)
            {
                if (bi < m && ai < n && bLines[bi] == aLines[ai])
                { result.Add((' ', bLines[bi])); bi++; ai++; }
                else if (ai < n && (bi >= m || dp[bi, ai + 1] >= dp[bi + 1, ai]))
                { result.Add(('+', aLines[ai])); ai++; }
                else
                { result.Add(('-', bLines[bi])); bi++; }
            }
            return result;
        }

        private static List<string> SplitLines(string text) =>
            string.IsNullOrEmpty(text)
                ? new List<string>()
                : new List<string>(text.Split('\n'));

        private static string HtmlEncode(string s) =>
            s?.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;") ?? string.Empty;

        private static bool IsBuiltinEvent(string name) =>
            name == "Start" || name == "Refresh" || name == "Load"
            || name == "After Trn" || name == "Exit";

        private static string GetParam(ToolCallEntry action, string key)
        {
            if (action.Parameters == null) return null;
            return action.Parameters.TryGetValue(key, out var v) ? v?.ToString() : null;
        }
    }
}
