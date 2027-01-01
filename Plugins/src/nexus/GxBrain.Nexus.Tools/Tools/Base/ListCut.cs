using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Tools.Tools.Base
{
    /// <summary>Recorte de listados: toda tool que corta una lista se lo dice al agente.</summary>
    public static class ListCut
    {
        /// <summary>Primeros <paramref name="max"/> elementos y, en una sola pasada, cuántos hay en total.</summary>
        public static List<T> Take<T>(IEnumerable<T> source, int max, out int total)
        {
            var kept = new List<T>();
            total = 0;
            foreach (var item in source)
            {
                if (total < max) kept.Add(item);
                total++;
            }
            return kept;
        }

        /// <summary>Para fuentes que no dan el total: pide uno de más y así sabe si hay otros.</summary>
        public static List<T> TakeProbing<T>(Func<int, IEnumerable<T>> fetch, int max, out bool truncated)
        {
            max = Math.Max(0, max);
            var items = fetch(max < int.MaxValue ? max + 1 : max).ToList();
            truncated = items.Count > max;
            return truncated ? items.GetRange(0, max) : items;
        }

        /// <summary>Agrega total, truncated y, solo si está cortada, message.</summary>
        public static JObject Describe(object payload, int shown, int total, string parameter)
        {
            bool truncated = total > shown;
            var result = JObject.FromObject(payload);
            result["total"] = total;
            return Flag(result, truncated, truncated ? Message(shown, total, parameter) : null);
        }

        /// <summary>Como <see cref="Describe"/>, cuando el total no se puede saber sin una consulta cara.</summary>
        public static JObject DescribeUnknownTotal(object payload, bool truncated, string message)
            => Flag(JObject.FromObject(payload), truncated, message);

        public static string Message(int shown, int total, string parameter)
            => $"Se muestran {shown} de {total}; pide {parameter} mayor para verlos todos";

        public static string MoreMessage(int shown, string parameter)
            => $"Se muestran {shown} y hay más (no se calcula el total); pide {parameter} mayor para ver más";

        private static JObject Flag(JObject result, bool truncated, string message)
        {
            result["truncated"] = truncated;
            if (truncated) result["message"] = message;
            return result;
        }
    }
}
