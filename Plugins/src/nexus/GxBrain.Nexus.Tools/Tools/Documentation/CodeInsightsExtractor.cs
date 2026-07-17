using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Análisis liviano por patrón de texto sobre el código COMPLETO de un objeto (source +
    /// rules + events, ANTES de truncar para el payload) — complejidad/tamaño, mensajes al
    /// usuario y uso de sesión/ClientStorage. No es un parser real de GeneXus, es una búsqueda
    /// de patrones (igual de espíritu que ParseSwaggerEndpoints): barato, sin tocar el SDK, y
    /// suficiente para las señales que pide la sección Calidad del Modelo / Manejo de errores.
    /// </summary>
    public static class CodeInsightsExtractor
    {
        private static readonly Regex DecisionKeywordRx = new Regex(
            @"\b(if|for\s+each|while|do\s+case|case\s+of|sub\s+case)\b",
            RegexOptions.IgnoreCase);

        private static readonly Regex MsgCallRx = new Regex(
            @"msg\s*\(\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);

        // Regla clásica de validación GeneXus: Error("texto") [if condición]; — el mensaje
        // literal ES la restricción de negocio en lenguaje humano (ej: Error("El cliente es
        // menor de edad") if ClienteEdad < 18;). Mismo espíritu que MsgCallRx.
        private static readonly Regex ErrorCallRx = new Regex(
            @"\bError\s*\(\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);

        private static readonly Regex SessionRx = new Regex(
            @"\b(SessionGet|SessionSet|ClientStorageGet|ClientStorageSet|WebSession)\b",
            RegexOptions.IgnoreCase);

        // Uso de Submit: dispara la ejecución ASÍNCRONA de otro procedimiento (batch). No
        // detecta si ESTE objeto es invocado como batch por otro (requeriría analizar el
        // source de toda la KB, no solo el propio) — solo si ESTE objeto arranca uno.
        private static readonly Regex SubmitRx = new Regex(
            @"\.Submit\s*\(", RegexOptions.IgnoreCase);

        public class Complexity
        {
            public int Lines;
            public int DecisionPoints;
        }

        /// <summary>Líneas no vacías y cantidad de palabras clave de decisión (If/For Each/Case/While/Do Case).</summary>
        public static Complexity AnalyzeComplexity(params string[] fullTexts)
        {
            int lines = 0, decisions = 0;
            foreach (var text in fullTexts)
            {
                if (string.IsNullOrEmpty(text)) continue;
                lines += text.Split('\n').Count(l => !string.IsNullOrWhiteSpace(l));
                decisions += DecisionKeywordRx.Matches(text).Count;
            }
            return new Complexity { Lines = lines, DecisionPoints = decisions };
        }

        /// <summary>Textos literales de llamadas a msg(...) o Error(...) — mensajes que ve el usuario ante error/aviso.</summary>
        public static List<string> ExtractUserMessages(params string[] fullTexts)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var text in fullTexts)
            {
                if (string.IsNullOrEmpty(text)) continue;
                foreach (Match m in MsgCallRx.Matches(text))
                {
                    var msg = m.Groups[1].Value.Trim();
                    if (msg.Length > 0 && seen.Add(msg)) result.Add(msg);
                }
                foreach (Match m in ErrorCallRx.Matches(text))
                {
                    var msg = m.Groups[1].Value.Trim();
                    if (msg.Length > 0 && seen.Add(msg)) result.Add(msg);
                }
            }
            return result;
        }

        /// <summary>Si el objeto usa SessionGet/SessionSet/ClientStorage/WebSession en algún lado.</summary>
        public static bool UsesSession(params string[] fullTexts)
        {
            foreach (var text in fullTexts)
            {
                if (!string.IsNullOrEmpty(text) && SessionRx.IsMatch(text)) return true;
            }
            return false;
        }

        /// <summary>Si el objeto dispara ejecución asíncrona de otro proceso vía .Submit(...).</summary>
        public static bool UsesSubmit(params string[] fullTexts)
        {
            foreach (var text in fullTexts)
            {
                if (!string.IsNullOrEmpty(text) && SubmitRx.IsMatch(text)) return true;
            }
            return false;
        }
    }
}
