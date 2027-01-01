using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>Todos los textos de los parámetros de un caso: candidatos a nombre de objeto. Lógica pura.</summary>
    public static class CaseNames
    {
        public static void Collect(object value, ICollection<string> names)
        {
            switch (value)
            {
                case null: return;
                case string text:
                    if (text.Length > 0 && text.Length <= 128) names.Add(text);
                    return;
                case JValue json: Collect(json.Value, names); return;
                case JObject json:
                    foreach (var property in json.Properties()) Collect(property.Value, names);
                    return;
                case IDictionary map:
                    foreach (var item in map.Values) Collect(item, names);
                    return;
                case IEnumerable list:
                    foreach (var item in list) Collect(item, names);
                    return;
            }
        }
    }
}
