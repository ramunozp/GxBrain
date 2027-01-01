using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GxBrain.Core.Formatting
{
    /// <summary>
    /// Formato propio de GxBrain para todo lo que se muestra al usuario, sea cual sea el cliente (Claude Code,
    /// opencode, chat del panel). Cuatro bloques, cada uno con un riel a la izquierda que dice qué es aunque la
    /// pantalla no muestre colores, y sin borde derecho, para que no se desarme cuando la terminal corta la línea:
    ///   pensando  ┆   lo que el modelo razona (lo escribe el modelo, siguiendo FormatGuide)
    ///   pregunta  ║   lo que se le pregunta al usuario
    ///   respuesta ┃   plan, avance y resultado
    ///   acción    ▌   lo que GxBrain está haciendo en la KB (lo escribe GxBrain, nunca el modelo)
    /// Única fuente del formato: las tools, las instrucciones para el modelo y el panel salen de aquí.
    /// </summary>
    public static class GxBrainBlocks
    {
        public const string ThinkingRail = "┆";
        public const string QuestionRail = "║";
        public const string AnswerRail   = "┃";
        public const string ActionRail   = "▌";
        public const string ActionBanner = "▌▌▌ GXBRAIN EN ACCIÓN";
        // Cita markdown delante de cada línea del bloque de acción: los clientes de terminal (Claude Code,
        // opencode) la dibujan con una barra lateral aunque no muestren colores, así lo que hace GxBrain se
        // distingue a simple vista del texto del modelo. El panel la quita al dibujar el bloque.
        public const string ActionQuote  = "> ";
        public const string StepWorking  = "⚙";
        public const string StepDone     = "✓";
        public const string StepFailed   = "✗";

        /// <summary>Bloque de lo que GxBrain está haciendo: banda, riel macizo y un paso por línea.</summary>
        public static string Action(string what, IEnumerable<string> steps)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{ActionQuote}{ActionBanner} ▸ {what}");
            foreach (var s in (steps ?? Enumerable.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)))
                sb.AppendLine($"{ActionQuote}{ActionRail}  {s.Trim()}");
            return sb.ToString().TrimEnd();
        }

        public static string Done(string text) => $"{StepDone} {text}";
        public static string Working(string text) => $"{StepWorking} {text}";
        public static string Failed(string text) => $"{StepFailed} {text}";

        /// <summary>Bloque de respuesta (plan, avance, resultado). Los bloques de código van sin riel, tal cual.</summary>
        public static string Answer(string title, string body)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"┏━ {title}");
            AppendRailed(sb, AnswerRail, body);
            sb.Append("┗━━");
            return sb.ToString();
        }

        /// <summary>
        /// Bloque de respuesta para la terminal: entero dentro de una sola cerca sin lenguaje y con riel en todas las
        /// líneas, también las de código (con su sangría). El cuerpo no debe traer cercas propias (ver AppendCode).
        /// </summary>
        public static string AnswerForTerminal(string title, string body)
        {
            var block = new StringBuilder();
            block.AppendLine($"┏━ {title}");
            foreach (var raw in (body ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.TrimEnd();
                block.AppendLine(line.Length == 0 ? AnswerRail : $"{AnswerRail}  {line}");
            }
            block.Append("┗━━");

            // La cerca debe ser más larga que cualquier serie de ` del contenido.
            int longest = 0, run = 0;
            var text = block.ToString();
            foreach (var c in text)
            {
                run = c == '`' ? run + 1 : 0;
                if (run > longest) longest = run;
            }
            var fence = new string('`', Math.Max(3, longest + 1));
            return fence + Environment.NewLine + text + Environment.NewLine + fence;
        }

        /// <summary>Código de un plan: con cerca genexus para el chat; suelto (lo cerca AnswerForTerminal) para la terminal.</summary>
        public static void AppendCode(StringBuilder sb, string code, bool fenced)
        {
            if (!fenced) { sb.AppendLine(code.Trim('\r', '\n').TrimEnd()); return; }
            sb.AppendLine("```genexus");
            sb.AppendLine(code.Trim());
            sb.AppendLine("```");
        }

        /// <summary>Quita el lenguaje de las cercas de la guía para hacer a mano (la terminal lo muestra como texto suelto).</summary>
        public static string PlainCodeFences(string markdown)
            => (markdown ?? string.Empty).Replace("```genexus\n", "```\n").Replace("```json\n", "```\n")
                .Replace("```genexus\r\n", "```\r\n").Replace("```json\r\n", "```\r\n");

        /// <summary>Bloque de pregunta al usuario.</summary>
        public static string Question(string body)
        {
            var sb = new StringBuilder();
            sb.AppendLine("╔═ PREGUNTA PARA TI");
            AppendRailed(sb, QuestionRail, body);
            sb.Append("╚══");
            return sb.ToString();
        }

        /// <summary>Bloque de razonamiento del modelo (referencia del formato; lo escribe el modelo).</summary>
        public static string Thinking(string body)
        {
            var sb = new StringBuilder();
            sb.AppendLine("┌┄ pensando");
            AppendRailed(sb, ThinkingRail, body);
            sb.Append("└┄");
            return sb.ToString();
        }

        // Riel en cada línea de texto; las líneas dentro de un bloque ``` van tal cual (el código no se toca).
        private static void AppendRailed(StringBuilder sb, string rail, string body)
        {
            bool inCode = false;
            foreach (var raw in (body ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.TrimEnd();
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    inCode = !inCode;
                    sb.AppendLine(line);
                    continue;
                }
                if (inCode) { sb.AppendLine(line); continue; }
                sb.AppendLine(line.Length == 0 ? rail : $"{rail}  {line}");
            }
        }

        /// <summary>
        /// Instrucciones para el modelo, iguales para todo cliente: cómo escribir con los bloques de GxBrain.
        /// Va en el campo "instructions" de MCP, en el archivo de instrucciones de la carpeta de la KB y en el
        /// prompt del chat del panel.
        /// </summary>
        public static string FormatGuide() => string.Join("\n",
            "Formato de respuesta GxBrain (obligatorio en todo lo que le escribas al usuario):",
            "- Lo que razonas o vas a hacer: bloque \"┌┄ pensando\", una idea por línea con \"┆ \", cerrado con \"└┄\". Breve.",
            "- Lo que le preguntas al usuario: bloque \"╔═ PREGUNTA PARA TI\", líneas con \"║ \", cerrado con \"╚══\". Una por bloque.",
            "- Tus respuestas, planes y resúmenes: bloque \"┏━ TÍTULO\", líneas con \"┃ \", cerrado con \"┗━━\".",
            "- Los bloques \"> ▌▌▌ GXBRAIN EN ACCIÓN\" los escribe GxBrain en sus respuestas: muéstralos tal cual, con el \"> \" de cada línea, sin resumirlos. Nunca escribas uno tú.",
            "- Las secciones \"PARA EL USUARIO\" que devuelven las tools ya vienen con este formato: cópialas tal cual (en otro idioma, traduce frases, no nombres ni código).",
            "- Tono configurado: en todo tu texto, también \"pensando\" y títulos; literales solo datos y lo que entrega GxBrain.",
            "- Sin borde derecho en ningún bloque. Los bloques de código van sin riel.",
            "- Dudas de GeneXus: primero los skills y el RAG de GxBrain; la web solo si ahí no está.",
            "- Nunca menciones objetos internos de GxBrain (temporales de validación) ni detalles de su funcionamiento interno.");
    }
}
