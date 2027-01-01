using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Guided;
using GxBrain.Nexus.Tools.Tools.Parts;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.ReadOnlyGuide
{
    /// <summary>
    /// Reglas puras para revisar una comprobación de la guía leyendo la KB: qué tool de lectura usar y cómo decidir si
    /// lo leído cumple. No escribe nada y no guarda estado.
    /// </summary>
    public static class GuidedReadRules
    {
        /// <summary>Lectura pedida al envoltorio de tools (siempre una tool de lectura de la lista permitida).</summary>
        public sealed class ReadRequest
        {
            public string Tool { get; set; }
            public Dictionary<string, object> Args { get; set; } = new Dictionary<string, object>();
        }

        /// <summary>Tool de lectura para la comprobación; null si el tipo no se sabe leer (se cuenta como pendiente).</summary>
        public static ReadRequest RequestFor(GuidedCheck c)
        {
            if (c == null) return null;
            switch (c.Kind)
            {
                case "object_exists":
                    return Request("check_object_exists", c.ObjectName, c.ObjectType);
                case "attribute_in_transaction":
                    var attr = Request("get_transaction_attributes", c.ObjectName, "Transaction");
                    // El nivel del plan (Detail); sin nivel, la tool usa el raíz (0), igual que GeneXus al crear.
                    if (attr != null && int.TryParse(c.Detail, out var levelIndex)) attr.Args["levelIndex"] = levelIndex;
                    return attr;
                case "level_in_transaction":
                    return Request("get_transaction_levels", c.ObjectName, "Transaction");
                case "variable_exists":
                    return Request("get_variables_part", c.ObjectName, c.ObjectType);
                case "property_value":
                    return Request("get_object_properties", c.ObjectName, c.ObjectType);
                case "code_in_part":
                    var part = Request("get_part_content", c.ObjectName, c.ObjectType);
                    if (part != null && !string.IsNullOrWhiteSpace(c.Detail)) part.Args["partName"] = c.Detail;
                    return part;
                case "event_present":
                    return Request("get_events_part", c.ObjectName, c.ObjectType);
                case "index_exists":
                    var idx = Request("table_manage_index", c.ObjectName, c.ObjectType);
                    if (idx != null) idx.Args["action"] = "list";
                    return idx;
                case "subtype_in_group":
                    return string.IsNullOrWhiteSpace(c.ObjectName) ? null
                        : new ReadRequest { Tool = "get_subtype_group", Args = { ["groupName"] = c.ObjectName } };
                case "object_absent":
                    return Request("check_object_exists", c.ObjectName, c.ObjectType);
                case "object_in_folder":
                    // get_object_context sin tipo: devuelve el módulo del objeto.
                    return string.IsNullOrWhiteSpace(c.ObjectName) ? null
                        : new ReadRequest { Tool = "get_object_context", Args = { ["objectName"] = c.ObjectName } };
                case "sdt_item_exists":
                case "sdt_level_exists":
                    return string.IsNullOrWhiteSpace(c.ObjectName) ? null
                        : new ReadRequest { Tool = "get_sdt_structure", Args = { ["objectName"] = c.ObjectName } };
                case "variable_description":
                    return Request("get_variables_part", c.ObjectName, c.ObjectType);
                case "form_controls":
                    {
                        var formRead = Request("get_part_content", c.ObjectName, c.ObjectType);
                        if (formRead != null) formRead.Args["partName"] = "WebFormPart";
                        return formRead;
                    }
                default:
                    return null;
            }
        }

        /// <summary>
        /// null si lo leído cumple la comprobación; si no, el texto de la comprobación para el usuario.
        /// Compara el nombre exacto (sin distinguir mayúsculas) contra el campo de nombre de cada elemento de la
        /// respuesta real de la tool (ver RequestFor), nunca por subcadena: ClienteId no es ActividadClienteId.
        /// </summary>
        public static string Missing(GuidedCheck c, JToken data)
        {
            if (c == null) return null;
            bool ok;
            switch (c.Kind)
            {
                case "object_exists":
                    ok = data != null && data["exists"] != null && data["exists"].Type == JTokenType.Boolean && data["exists"].Value<bool>();
                    break;
                case "code_in_part":
                    // Mismo criterio que la revisión de textos escritos: lo escrito debe estar dentro de lo guardado.
                    var saved = ContentOf(data);
                    if (string.IsNullOrEmpty(c.Expected)) return null;
                    var diff = ReadBackText.Missing(c.UserText ?? c.ObjectName ?? c.Kind, c.Expected, saved);
                    return diff == null ? null : (c.UserText ?? diff);
                case "subtype_in_group":
                    // get_subtype_group: subtypes[] { name, supertype }
                    var sub = FindByName(data, "subtypes", "name", c.Target);
                    ok = sub != null && (IsEmpty(c.Expected) || Eq(Str(sub["supertype"]), c.Expected));
                    break;
                case "property_value":
                    // get_object_properties: allProperties[] { name, value }; el valor se compara con el del plan.
                    var current = Mcp.Diff.PropertyValueLookup.Find(data as JObject, c.Detail);
                    ok = current != null && (IsEmpty(c.Expected) || Eq(current, c.Expected));
                    break;
                case "event_present":
                    {
                        // get_events_part devuelve el texto de la parte: el evento debe aparecer como su cabecera exacta
                        // y su código (el de la acción) debe estar dentro de su bloque Event ... EndEvent.
                        var eventSource = ContentOfEvents(data);
                        ok = !IsEmpty(c.Target) && HasEventHeader(eventSource, c.Target);
                        if (ok && !IsEmpty(c.Expected))
                        {
                            var eventDiff = ReadBackText.Missing(c.UserText ?? c.Kind, c.Expected, EventBody(eventSource, c.Target));
                            return eventDiff == null ? null : (c.UserText ?? eventDiff);
                        }
                    }
                    break;
                case "attribute_in_transaction":
                    // get_transaction_attributes (nivel pedido): attributes[] { name, type, length }.
                    var attr = FindByName(data, "attributes", "name", c.Target);
                    ok = attr != null
                        && (IsEmpty(c.ExpectedType) || NormType(Str(attr["type"])) == NormType(c.ExpectedType))
                        && (c.ExpectedLength == null || (attr["length"] != null && attr["length"].Type == JTokenType.Integer && attr["length"].Value<int>() == c.ExpectedLength.Value));
                    break;
                case "level_in_transaction":
                    // get_transaction_levels: levels[] { levelName }.
                    ok = FindByName(data, "levels", "levelName", c.Target) != null;
                    break;
                case "variable_exists":
                    {
                        // get_variables_part: variables[] { name, dataType, length, basedOnAttribute, sdtName, description }.
                        var variable = FindByName(data, "variables", "name", c.Target);
                        ok = variable != null
                            && (IsEmpty(c.ExpectedType) || NormType(Str(variable["dataType"])) == NormType(c.ExpectedType))
                            && (c.ExpectedLength == null || IsInt(variable["length"], c.ExpectedLength.Value))
                            && (IsEmpty(c.Expected) || Eq(Str(variable["basedOnAttribute"]), c.Expected) || Eq(Str(variable["sdtName"]), c.Expected));
                    }
                    break;
                case "variable_description":
                    {
                        var described = FindByName(data, "variables", "name", c.Target);
                        ok = described != null && Eq(Str(described["description"]), c.Expected);
                    }
                    break;
                case "object_absent":
                    // check_object_exists: exists debe ser false.
                    ok = data != null && data["exists"] != null && data["exists"].Type == JTokenType.Boolean && !data["exists"].Value<bool>();
                    break;
                case "object_in_folder":
                    // get_object_context: module. Una carpeta dentro del módulo no se devuelve: si no coincide con el módulo, queda pendiente.
                    ok = Eq(Str(data?["module"]), c.Expected);
                    break;
                case "sdt_item_exists":
                    {
                        // get_sdt_structure: items[] { name, type, basedOnDomain, isCollection } (ítems de la raíz).
                        var item = FindByName(data, "items", "name", c.Target);
                        ok = item != null
                            && (IsEmpty(c.ExpectedType) || NormType(Str(item["type"])) == NormType(c.ExpectedType))
                            && (IsEmpty(c.Expected) || Eq(Str(item["basedOnDomain"]), WithoutModule(c.Expected)));
                    }
                    break;
                case "sdt_level_exists":
                    {
                        // Un nivel es un elemento con items[]. Sin padre, se busca en la raíz; con padre, dentro de ese nivel.
                        var scope = data?["items"] as JArray;
                        if (!IsEmpty(c.Detail)) scope = FindNodeDeep(scope, c.Detail)?["items"] as JArray;
                        ok = scope != null && scope.Any(n => Eq(Str(n["name"]), c.Target) && n["items"] is JArray);
                    }
                    break;
                case "form_controls":
                    {
                        // get_part_content (WebFormPart): cada control escrito debe estar en el formulario guardado.
                        var formMissing = ReadBackText.MissingControls(c.Expected, ContentOf(data));
                        return formMissing == null ? null : (c.UserText ?? formMissing);
                    }
                case "index_exists":
                    // table_manage_index (list): indexes[] { name, members[] }; las columnas del plan van en orden.
                    var idx = FindByName(data, "indexes", "name", c.Target);
                    ok = idx != null && (IsEmpty(c.Expected) || SameColumns(idx["members"], c.Expected));
                    break;
                default:
                    ok = false;
                    break;
            }
            return ok ? null : (c.UserText ?? c.Kind);
        }

        // Elemento de data[arrayKey] cuyo campo nameKey coincide exactamente (sin mayúsculas) con name. Null si no hay.
        private static JToken FindByName(JToken data, string arrayKey, string nameKey, string name)
        {
            if (data == null || IsEmpty(name)) return null;
            if (!(data[arrayKey] is JArray items)) return null;
            foreach (var item in items)
                if (Eq(Str(item[nameKey]), name)) return item;
            return null;
        }

        // get_events_part devuelve { events: "<texto de la parte>" }.
        private static string ContentOfEvents(JToken data)
        {
            var events = data?["events"];
            return events != null && events.Type == JTokenType.String ? events.Value<string>() : string.Empty;
        }

        // Cabecera de evento exacta: Event 'Nombre' / Event Nombre (la comilla es opcional; el nombre entero, no un prefijo).
        private static bool HasEventHeader(string source, string name)
        {
            if (string.IsNullOrEmpty(source)) return false;
            return System.Text.RegularExpressions.Regex.IsMatch(source, EventHeaderPattern(name));
        }

        // Cabecera exacta de un evento (comilla opcional, línea completa).
        private static string EventHeaderPattern(string name)
            => @"(?im)^\s*event\s+['""]?" + System.Text.RegularExpressions.Regex.Escape(name.Trim()) + @"['""]?\s*$";

        // Código del evento: lo que hay entre su cabecera y el EndEvent que la cierra. Vacío si no hay cabecera.
        private static string EventBody(string source, string name)
        {
            if (string.IsNullOrEmpty(source) || IsEmpty(name)) return string.Empty;
            var header = System.Text.RegularExpressions.Regex.Match(source, EventHeaderPattern(name));
            if (!header.Success) return string.Empty;
            var rest = source.Substring(header.Index + header.Length);
            var end = System.Text.RegularExpressions.Regex.Match(rest, @"(?im)^\s*endevent\b");
            return end.Success ? rest.Substring(0, end.Index) : rest;
        }

        // Nodo con ese nombre dentro del árbol de items/niveles del SDT (recorre los sub-niveles). Null si no hay.
        private static JToken FindNodeDeep(JArray nodes, string name)
        {
            if (nodes == null || IsEmpty(name)) return null;
            foreach (var node in nodes)
            {
                if (Eq(Str(node["name"]), name)) return node;
                var found = FindNodeDeep(node["items"] as JArray, name);
                if (found != null) return found;
            }
            return null;
        }

        // Entero exacto en un token JSON (no decimal ni texto).
        private static bool IsInt(JToken t, int expected)
            => t != null && t.Type == JTokenType.Integer && t.Value<int>() == expected;

        // Columnas del índice (members) frente a las del plan ("A, B"): mismos nombres, mismo orden.
        private static bool SameColumns(JToken members, string expected)
        {
            if (!(members is JArray list)) return false;
            var want = expected.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            var have = list.Select(m => Str(m)).ToList();
            if (want.Count != have.Count) return false;
            for (int i = 0; i < want.Count; i++)
                if (!Eq(have[i], want[i])) return false;
            return true;
        }

        // Tipo del KB y del plan, comparables: sin mayúsculas, sin "GX_" ni signos.
        private static string NormType(string t)
        {
            var s = (t ?? string.Empty).ToUpperInvariant().Replace("GX_", string.Empty);
            s = new string(s.Where(c => char.IsLetterOrDigit(c)).ToArray());
            // Nombres distintos para el mismo tipo en el SDK y en el plan.
            return s == "INT" ? "NUMERIC" : s == "CHAR" ? "CHARACTER" : s;
        }

        private static string Str(JToken t) => t == null || t.Type == JTokenType.Null ? null : t.ToString();

        private static bool Eq(string a, string b)
            => string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);

        // La lectura devuelve el dominio sin módulo; el plan puede pedirlo como 'Modulo.Dominio'.
        private static string WithoutModule(string name) => name.Substring(name.LastIndexOf('.') + 1);

        private static bool IsEmpty(string s) => string.IsNullOrWhiteSpace(s);

        private static ReadRequest Request(string tool, string name, string type)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var args = new Dictionary<string, object> { ["objectName"] = name };
            if (!string.IsNullOrWhiteSpace(type)) args["objectType"] = type;
            return new ReadRequest { Tool = tool, Args = args };
        }

        private static string ContentOf(JToken data)
        {
            if (data == null) return string.Empty;
            var content = data["content"] ?? data["source"];
            return content != null && content.Type == JTokenType.String ? content.Value<string>() : string.Empty;
        }
    }
}
