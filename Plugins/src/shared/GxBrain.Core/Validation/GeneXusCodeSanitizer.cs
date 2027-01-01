using System.Text;

namespace GxBrain.Core.Validation
{
    /// <summary>
    /// Quita comentarios (y opcionalmente el contenido de los literales de texto) del código GeneXus en una
    /// sola pasada, para que las heurísticas de texto no lean como código lo que está dentro de un string o
    /// de un comentario (y un "//" dentro de un string no corte la línea).
    /// </summary>
    public static class GeneXusCodeSanitizer
    {
        public static string Clean(string code, bool blankStrings = true)
        {
            if (string.IsNullOrEmpty(code)) return code;
            var sb = new StringBuilder(code.Length);
            int i = 0, n = code.Length;
            while (i < n)
            {
                char c = code[i];
                char next = i + 1 < n ? code[i + 1] : '\0';
                if (c == '/' && next == '*')
                {
                    int end = code.IndexOf("*/", i + 2, System.StringComparison.Ordinal);
                    if (end >= 0)
                    {
                        // Se conservan los saltos de línea para no juntar sentencias.
                        sb.Append(' ');
                        for (; i < end + 2; i++)
                            if (code[i] == '\n') sb.Append('\n');
                        continue;
                    }
                }
                else if (c == '/' && next == '/')
                {
                    while (i < n && code[i] != '\n') i++;
                    continue;
                }
                else if (c == '\'' || c == '"')
                {
                    int end = i + 1;
                    while (end < n && code[end] != c && code[end] != '\n') end++;
                    bool closed = end < n && code[end] == c;
                    if (blankStrings) sb.Append(c).Append(c);
                    else sb.Append(code, i, (closed ? end + 1 : end) - i);
                    i = closed ? end + 1 : end;
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }
    }
}
