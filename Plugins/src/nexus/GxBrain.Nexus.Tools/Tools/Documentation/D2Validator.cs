using System.Collections.Generic;
using System.Text.RegularExpressions;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>Resultado de validar un bloque ```d2``` puntual del reporte.</summary>
    internal sealed class D2BlockResult
    {
        public int Index;
        public string Code;       // contenido entre los fences, tal cual quedó en el markdown
        public int StartIndex;    // posición del fence de apertura en el markdown original
        public int Length;        // largo total del bloque (```d2 ... ```incluidos)
        public bool Ok = true;
        public string Error;
    }

    /// <summary>
    /// Valida cada bloque ```d2``` de un reporte con 'd2 validate' — el binario Go standalone
    /// empaquetado con el plugin (knowledge/d2-validator/d2.exe), sin dependencias externas.
    /// Best-effort: si el binario no está disponible, devuelve todo Ok=true (no bloquea el
    /// reporte).
    /// </summary>
    internal static class D2Validator
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(D2Validator));

        private static readonly Regex D2BlockRx =
            new Regex("```d2(.*?)```", RegexOptions.Singleline);

        public static List<D2BlockResult> Validate(string markdown)
        {
            var blocks = new List<D2BlockResult>();
            if (string.IsNullOrEmpty(markdown)) return blocks;

            var matches = D2BlockRx.Matches(markdown);
            if (matches.Count == 0) return blocks;

            foreach (Match m in matches)
            {
                blocks.Add(new D2BlockResult
                {
                    Index = blocks.Count,
                    Code = m.Groups[1].Value,
                    StartIndex = m.Index,
                    Length = m.Length
                });
            }

            var d2Exe = D2Runner.FindD2Exe();
            if (d2Exe == null)
            {
                Log.Warn("D2Validator: d2.exe no encontrado (knowledge/d2-validator/) — se omite la validación real.");
                return blocks;
            }

            var brokenCount = 0;
            foreach (var b in blocks)
            {
                var (ok, error) = D2Runner.Validate(d2Exe, b.Code);
                b.Ok = ok;
                b.Error = error;
                if (!ok) brokenCount++;
            }

            if (brokenCount > 0)
                Log.Info($"D2Validator: {brokenCount}/{blocks.Count} diagrama(s) no compilan.");

            return blocks;
        }

        public static Regex BlockRx => D2BlockRx;
    }
}
