using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    // Nombres que el plan hace existir además de los de create_object: el nombre nuevo de rename_object y la
    // clave de un nivel nuevo. Todos van a temporal: validar nunca escribe en la KB con un nombre real.
    public partial class DryRunEngine
    {
        private const string RenameTool = "rename_object";

        private static bool IsRename(ToolCallEntry a)
            => string.Equals(ToolNameNormalizer.Normalize(a?.Tool), RenameTool, StringComparison.OrdinalIgnoreCase);

        // Objeto (grupo) de cada acción. Las que usan el nombre nuevo DESPUÉS de un rename_object son del mismo
        // objeto que se renombra.
        private static List<string> GroupNames(IList<ToolCallEntry> actions)
        {
            var created = new HashSet<string>(actions.Where(IsCreate).Select(a => GetParam(a, "objectName") ?? string.Empty),
                StringComparer.OrdinalIgnoreCase);
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var names = new List<string>();
            foreach (var a in actions)
            {
                var name = GetParam(a, "objectName");
                if (name != null && !created.Contains(name) && renamed.TryGetValue(name, out var source)) name = source;
                names.Add(name);
                var newName = IsRename(a) ? GetParam(a, "newObjectName") : null;
                if (!string.IsNullOrWhiteSpace(newName) && !string.IsNullOrWhiteSpace(name)
                    && !string.Equals(newName, name, StringComparison.OrdinalIgnoreCase))
                    renamed[newName] = name;
            }
            return names;
        }

        // Nombres nuevos de los renombrados → su temporal, para las referencias desde otras acciones.
        private void AddRenameTemps(IEnumerable<string> groups, Dictionary<string, List<ToolCallEntry>> groupActions,
            Dictionary<string, string> groupTypes, Dictionary<string, string> objectRenameMap)
        {
            foreach (var objName in groups.ToList())
                foreach (var a in groupActions[objName].Where(IsRename))
                {
                    var newName = GetParam(a, "newObjectName");
                    if (!string.IsNullOrWhiteSpace(newName) && !objectRenameMap.ContainsKey(newName))
                        objectRenameMap[newName] = TempObjectName(newName, groupTypes[objName]);
                }
        }

        // La clave de un nivel nuevo la crea add_transaction_level como atributo global. Una que ya existe en la
        // KB no es del plan y conserva su nombre.
        private void AddLevelKeyTemps(IEnumerable<ToolCallEntry> actions, Dictionary<string, string> attrRenameMap,
            SessionContext session)
        {
            foreach (var a in actions.Where(x => string.Equals(ToolNameNormalizer.Normalize(x.Tool),
                "add_transaction_level", StringComparison.OrdinalIgnoreCase)))
            {
                var key = GetParam(a, "keyAttributeName");
                if (!string.IsNullOrWhiteSpace(key) && !attrRenameMap.ContainsKey(key) && AttributeInKb(key, session) != true)
                    attrRenameMap[key] = TempAttrName(key);
            }
        }

        // Ejecuta el renombrado sobre el temporal, hacia el nombre temporal del nombre nuevo.
        // false = no se ejecuta: el nombre nuevo ya está ocupado en la KB.
        private bool PrepareRename(ToolCallEntry action, Dictionary<string, object> pars, string objName,
            GroupDryRunState state, IEnumerable<ToolCallEntry> plan, DryRunResult result, SessionContext session)
        {
            var newName = GetParam(action, "newObjectName");
            if (string.IsNullOrWhiteSpace(newName)) return true; // la tool informa el parámetro faltante
            var oldName = GetParam(action, "objectName") ?? objName;
            if (!string.Equals(newName, oldName, StringComparison.OrdinalIgnoreCase)
                && !plan.Any(x => string.Equals(ToolNameNormalizer.Normalize(x.Tool), "delete_object", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(GetParam(x, "objectName"), newName, StringComparison.OrdinalIgnoreCase))
                && TempStillExists(newName, state.ObjType, session) == true)
            {
                result.Errores.Add($"{state.ObjType}:{objName}: ya existe un objeto llamado '{newName}'.");
                return false;
            }

            var newTemp = TempObjectName(newName, state.ObjType);
            // Solo mayúsculas distintas: es el mismo temporal, no hay residuo que borrar.
            if (!string.Equals(newTemp, state.CurrentName, StringComparison.OrdinalIgnoreCase))
                CleanupResidualTemp(newTemp, state.ObjType, session);
            pars["newObjectName"] = newTemp;
            state.RenamedTo = newTemp; // antes de ejecutar: la limpieza cubre los dos nombres aunque falle
            return true;
        }

        // GeneXus guarda cada color de paleta como un objeto global (ThemeColor): también va con nombre temporal.
        private static void RemapThemeColor(string tool, Dictionary<string, object> pars, GroupDryRunState state)
        {
            if (!string.Equals(tool, "add_theme_color", StringComparison.OrdinalIgnoreCase)
                || !pars.TryGetValue("colorName", out var raw) || string.IsNullOrWhiteSpace(raw?.ToString())) return;
            var temp = TempNameBuilder.Build(raw.ToString(), 128);
            pars["colorName"] = temp;
            state.TempColors.Add(temp);
        }

        // suggest_code_hunks: 'content' es código nuevo. 'anchor' busca texto del temporal, que solo tiene nombres
        // temporales cuando el objeto lo crea el plan.
        private static void RemapHunks(Dictionary<string, object> pars, bool newObject,
            Dictionary<string, string> attrRenameMap, Dictionary<string, string> objectRenameMap,
            Dictionary<string, string> objectModules)
        {
            if (!pars.TryGetValue("hunks", out var raw) || raw == null) return;
            try
            {
                var hunks = raw is JArray array ? (JArray)array.DeepClone() : JArray.Parse(raw.ToString());
                foreach (var hunk in hunks.OfType<JObject>())
                    foreach (var key in newObject ? new[] { "content", "anchor" } : new[] { "content" })
                    {
                        var code = hunk.Value<string>(key);
                        if (string.IsNullOrEmpty(code)) continue;
                        var copy = new Dictionary<string, object> { { "content", code } };
                        RemapAttributeReferences(copy, attrRenameMap);
                        RemapObjectReferences(copy, objectRenameMap, objectModules);
                        hunk[key] = (string)copy["content"];
                    }
                pars["hunks"] = hunks.ToString(Newtonsoft.Json.Formatting.None);
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] 'hunks' no es un JSON legible: {ex.Message}");
            }
        }
    }
}
