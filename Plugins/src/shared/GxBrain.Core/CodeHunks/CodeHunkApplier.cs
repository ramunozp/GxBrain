using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GxBrain.Core.Models;

namespace GxBrain.Core.CodeHunks
{
    // Motor puro (sin dependencia del SDK GeneXus) que aplica una lista de CodeHunk sobre el
    // contenido REAL de una part, sin retranscribir ni duplicar una sola línea que no fue pedida.
    // Reemplaza el patrón anterior (pedirle al LLM la part entera reescrita, comentar todo el
    // bloque y pegarlo debajo del original) — ver CURRENT_TASK_SPEC / GxBrainCoordinator.Agents.cs.
    //
    // Regla dura: cada hunk debe anclar a texto que existe TAL CUAL en el contenido actual. Si no
    // matchea (ni una vez, o más de una vez = ambiguo), se rechaza — nunca se inserta a ciegas ni
    // se adivina la posición.
    public static class CodeHunkApplier
    {
        public const string TagPrefix = "GxBrain Agente:";

        public class HunkError
        {
            public CodeHunk Hunk { get; set; }
            public string Reason { get; set; }
        }

        // Devuelve el nuevo contenido si TODOS los hunks matchearon sin ambigüedad ni superposición;
        // si alguno falla, no aplica ninguno (todo o nada) y devuelve null con 'errors' poblado —
        // así el llamador puede pedirle al LLM que vuelva a leer la part y corrija el ancla, en vez
        // de aplicar la mitad de una propuesta.
        public static string Apply(string existingContent, IReadOnlyList<CodeHunk> hunks, string agentName,
            out List<HunkError> errors, out int duplicateCount)
        {
            errors = new List<HunkError>();
            duplicateCount = 0;
            if (hunks == null || hunks.Count == 0)
            {
                errors.Add(new HunkError { Hunk = null, Reason = "No se recibió ningún hunk." });
                return null;
            }

            // Part vacía (objeto/part recién creada, sin código): el riesgo original del ancla
            // (duplicar el archivo completo / corromper literales al retranscribir contenido
            // EXISTENTE) no puede ocurrir porque no hay contenido previo que preservar. Se deriva
            // del contenido real (no de una bandera externa tipo "isNewObject" del camino legado)
            // para cubrir cualquier part vacía, no solo objetos recién creados. Ver causa raíz
            // confirmada en 02_researcher_findings.md / 03_arquitecto_specs.json de la corrida
            // 2026-07-23_172456_rediseno-suggest-code-hunks.
            if (string.IsNullOrWhiteSpace(existingContent))
                return ApplyOnEmptyPart(hunks, agentName, out errors, out duplicateCount);

            var lines = NormalizeLines(existingContent);
            var matches = new List<(CodeHunk Hunk, int Start, int Length)>();

            foreach (var hunk in hunks)
            {
                if (hunk.Op == HunkOperation.Unknown)
                {
                    errors.Add(new HunkError { Hunk = hunk, Reason = "Operación desconocida (usar insert_after/insert_before/replace/delete)." });
                    continue;
                }
                if (string.IsNullOrWhiteSpace(hunk.Anchor))
                {
                    errors.Add(new HunkError { Hunk = hunk, Reason = "Anchor vacío — hace falta el texto exacto existente a ubicar." });
                    continue;
                }

                var anchorLines = NormalizeLines(hunk.Anchor);
                var found = FindAllOccurrences(lines, anchorLines);
                if (found.Count == 0)
                {
                    errors.Add(new HunkError { Hunk = hunk, Reason = "El anchor no se encontró tal cual en el contenido actual — releer la part y usar texto exacto." });
                    continue;
                }
                if (found.Count > 1)
                {
                    errors.Add(new HunkError { Hunk = hunk, Reason = $"El anchor aparece {found.Count} veces — es ambiguo, hace falta un anchor más largo/específico." });
                    continue;
                }

                matches.Add((hunk, found[0], anchorLines.Count));
            }

            if (errors.Count > 0) return null;

            matches.Sort((a, b) => a.Start.CompareTo(b.Start));
            for (int i = 1; i < matches.Count; i++)
            {
                var prev = matches[i - 1];
                var cur = matches[i];
                if (cur.Start < prev.Start + prev.Length)
                {
                    errors.Add(new HunkError { Hunk = cur.Hunk, Reason = "El anchor se superpone con otro hunk de la misma propuesta." });
                }
            }
            if (errors.Count > 0) return null;

            var result = new StringBuilder();
            int cursor = 0;
            duplicateCount = 0;
            foreach (var m in matches)
            {
                AppendLines(result, lines, cursor, m.Start); // líneas sin tocar, antes del ancla

                if (m.Hunk.Op == HunkOperation.InsertBefore)
                {
                    // Indentación de la PRIMERA línea del ancla — el comentario tiene que quedar a la
                    // misma columna que el código de al lado, si no se ve "desalineado" en el editor
                    // (bug real, reportado 2026-07-22: el código estaba indentado y el comentario
                    // salía pegado a la columna 0).
                    var indent = GetIndent(lines[m.Start]);
                    // Escanea el bloque de comentarios INMEDIATAMENTE ANTES del ancla (de CUALQUIER
                    // agente, no solo el que está proponiendo ahora) — si ya hay una sugerencia con
                    // el mismo contenido, no se apila una copia más. Bug real, reproducido
                    // (2026-07-21): dos agentes con nombres distintos ("revisor-foreach-defined-by",
                    // "agente-defined-by") proponían EXACTAMENTE lo mismo y cada uno pasaba su propio
                    // chequeo de duplicado (que solo mira SU PROPIO nombre) — la comparación tiene que
                    // ser por CONTENIDO, no por quién lo propuso.
                    if (IsDuplicateSuggestion(lines, m.Start, backward: true, m.Hunk, indent))
                        duplicateCount++;
                    else
                        AppendSuggestion(result, m.Hunk, agentName, indent);
                }

                AppendLines(result, lines, m.Start, m.Start + m.Length); // el ancla, SIEMPRE intacta

                if (m.Hunk.Op == HunkOperation.InsertAfter || m.Hunk.Op == HunkOperation.Replace || m.Hunk.Op == HunkOperation.Delete)
                {
                    // Indentación de la ÚLTIMA línea del ancla, mismo criterio que arriba.
                    var indent = GetIndent(lines[m.Start + m.Length - 1]);
                    if (IsDuplicateSuggestion(lines, m.Start + m.Length, backward: false, m.Hunk, indent))
                        duplicateCount++;
                    else
                        AppendSuggestion(result, m.Hunk, agentName, indent);
                }

                cursor = m.Start + m.Length;
            }
            AppendLines(result, lines, cursor, lines.Count); // resto del archivo, sin tocar

            return result.ToString();
        }

        // Variante de salida SOLO para validación (Problema 2, corrida 2026-07-23_222309): aplica los
        // hunks con su Content DESCOMENTADO en el anchor (insert_after/insert_before/replace),
        // ignorando delete, para producir el source ACTIVO hipotético que el usuario obtendría si
        // descomentara la sugerencia. Nunca persiste, nunca reemplaza a Apply (que sigue produciendo
        // la versión comentada real que ve el usuario) — este método solo alimenta al validador de
        // sintaxis/dominio ANTES de comentar (AgentCodeDomainValidator + validate_part_syntax).
        //
        // A diferencia de Apply (todo-o-nada), aquí se degrada con gracia: un hunk cuyo anchor no
        // matchea exacto (o es ambiguo) no puede ubicarse con precisión, pero su Content se agrega
        // igual al final del preview — mejor validar de más (una posición aproximada) que dejar
        // código sin validar del todo. 'unplacedHunks' devuelve, a título diagnóstico, cuáles no se
        // pudieron ubicar con precisión (el llamador puede loguearlo; no es un motivo de rechazo).
        public static string BuildActivePreview(string existingContent, IReadOnlyList<CodeHunk> hunks,
            out List<HunkError> unplacedHunks)
        {
            unplacedHunks = new List<HunkError>();
            if (hunks == null || hunks.Count == 0) return existingContent ?? string.Empty;

            var lines = NormalizeLines(existingContent ?? string.Empty);
            var matches = new List<(CodeHunk Hunk, int Start, int Length)>();
            var unplaced = new List<CodeHunk>();

            foreach (var hunk in hunks)
            {
                if (hunk.Op == HunkOperation.Unknown || hunk.Op == HunkOperation.Delete)
                    continue; // delete no aporta código activo nuevo que validar

                if (string.IsNullOrWhiteSpace(hunk.Anchor))
                {
                    unplacedHunks.Add(new HunkError { Hunk = hunk, Reason = "Anchor vacío (part nueva/vacía) — Content agregado al final del preview." });
                    unplaced.Add(hunk);
                    continue;
                }

                var anchorLines = NormalizeLines(hunk.Anchor);
                var found = FindAllOccurrences(lines, anchorLines);
                if (found.Count == 1)
                {
                    matches.Add((hunk, found[0], anchorLines.Count));
                }
                else
                {
                    unplacedHunks.Add(new HunkError
                    {
                        Hunk = hunk,
                        Reason = found.Count == 0
                            ? "Anchor no encontrado en el preview — Content agregado al final igual."
                            : "Anchor ambiguo en el preview — Content agregado al final igual."
                    });
                    unplaced.Add(hunk);
                }
            }

            matches.Sort((a, b) => a.Start.CompareTo(b.Start));
            var result = new StringBuilder();
            int cursor = 0;
            foreach (var m in matches)
            {
                AppendLines(result, lines, cursor, m.Start);
                if (m.Hunk.Op == HunkOperation.InsertBefore)
                    AppendActiveContent(result, m.Hunk.Content);
                AppendLines(result, lines, m.Start, m.Start + m.Length);
                if (m.Hunk.Op == HunkOperation.InsertAfter || m.Hunk.Op == HunkOperation.Replace)
                    AppendActiveContent(result, m.Hunk.Content);
                cursor = m.Start + m.Length;
            }
            AppendLines(result, lines, cursor, lines.Count);

            foreach (var hunk in unplaced)
                AppendActiveContent(result, hunk.Content);

            return result.ToString();
        }

        private static void AppendActiveContent(StringBuilder sb, string content)
        {
            if (string.IsNullOrEmpty(content)) return;
            foreach (var line in NormalizeLines(content))
                sb.AppendLine(line);
        }

        // Camino para part completamente vacía (o solo espacios/saltos de línea): no hay "dónde"
        // proteger ni contenido previo que preservar, así que el Anchor se ignora por completo en
        // insert_after/insert_before — el Content se agrega comentado directo, desde la columna 0.
        // replace/delete no tienen sentido aquí (no hay línea/bloque que reemplazar ni eliminar) y se
        // rechazan con un mensaje propio. Política todo-o-nada, igual que Apply: un solo hunk con
        // error descarta toda la propuesta.
        private static string ApplyOnEmptyPart(IReadOnlyList<CodeHunk> hunks, string agentName,
            out List<HunkError> errors, out int duplicateCount)
        {
            errors = new List<HunkError>();
            duplicateCount = 0;
            var result = new StringBuilder();
            var accLines = new List<string>();

            foreach (var hunk in hunks)
            {
                switch (hunk.Op)
                {
                    case HunkOperation.InsertAfter:
                    case HunkOperation.InsertBefore:
                        // El Anchor se ignora a propósito: en una part vacía no hay texto previo
                        // contra el cual ubicarse, esté el Anchor vacío o no.
                        if (IsDuplicateSuggestion(accLines, accLines.Count, backward: true, hunk, string.Empty))
                        {
                            duplicateCount++;
                            continue;
                        }
                        AppendSuggestion(result, hunk, agentName, string.Empty);
                        // NormalizeLines sobre el StringBuilder acumulado agrega una línea vacía al
                        // final (la propia AppendLine termina en salto de línea) — se descarta antes
                        // de guardarla como buffer de comparación, si no IsDuplicateSuggestion empieza
                        // a escanear hacia atrás desde esa línea vacía y nunca llega al comentario real.
                        accLines = NormalizeLines(result.ToString());
                        if (accLines.Count > 0 && accLines[accLines.Count - 1] == string.Empty)
                            accLines.RemoveAt(accLines.Count - 1);
                        break;

                    case HunkOperation.Replace:
                        errors.Add(new HunkError
                        {
                            Hunk = hunk,
                            Reason = "La part está vacía — no hay contenido que reemplazar. Usa insert_after/insert_before para agregar contenido nuevo."
                        });
                        break;

                    case HunkOperation.Delete:
                        errors.Add(new HunkError
                        {
                            Hunk = hunk,
                            Reason = "La part está vacía — no hay contenido que eliminar. Usa insert_after/insert_before para agregar contenido nuevo."
                        });
                        break;

                    default:
                        errors.Add(new HunkError { Hunk = hunk, Reason = "Operación desconocida (usar insert_after/insert_before/replace/delete)." });
                        break;
                }
            }

            if (errors.Count > 0) return null;
            return result.ToString();
        }

        // Recorre el bloque contiguo de líneas '//' pegado al punto de inserción (hacia adelante o
        // hacia atrás según el op) y busca si YA contiene, textual, la propuesta que este hunk está
        // por agregar — sin importar qué agente la haya dejado. Agnóstico al nombre del agente a
        // propósito: la duplicación real que hay que evitar es "mismo contenido en el mismo lugar",
        // no "mismo agente".
        private static bool IsDuplicateSuggestion(List<string> lines, int fromIndex, bool backward, CodeHunk hunk, string indent)
        {
            var runLines = new List<string>();
            if (backward)
            {
                int i = fromIndex - 1;
                while (i >= 0 && lines[i].TrimStart().StartsWith("//")) { runLines.Insert(0, lines[i]); i--; }
            }
            else
            {
                int i = fromIndex;
                while (i < lines.Count && lines[i].TrimStart().StartsWith("//")) { runLines.Add(lines[i]); i++; }
            }
            if (runLines.Count == 0) return false;

            var run = string.Join("\n", runLines);

            if (hunk.Op == HunkOperation.Delete)
                return run.Contains("sugerencia automática, eliminar la línea/bloque anterior");

            var contentLines = NormalizeLines(hunk.Content);
            if (contentLines.Count == 1)
            {
                // Formato de una sola línea (ver AppendSuggestion): el nombre del agente queda DENTRO
                // del comentario "/* ... */" al final, así que la comparación de duplicado ignora esa
                // parte (agnóstica al agente) y solo mira "// <contenido> /*" como prefijo.
                var singleLinePrefix = $"{indent}// {contentLines[0]} /*";
                return run.Contains(singleLinePrefix);
            }

            var signature = string.Join("\n", contentLines.Select(l => indent + "// " + l));
            return !string.IsNullOrEmpty(signature) && run.Contains(signature);
        }

        private static string GetVerb(HunkOperation op)
        {
            switch (op)
            {
                case HunkOperation.InsertAfter:
                case HunkOperation.InsertBefore:
                    return "agregar";
                case HunkOperation.Replace:
                    return "reemplazar la línea/bloque anterior por";
                default:
                    return "eliminar la línea/bloque anterior (no se usa)";
            }
        }

        // 'indent' es el espacio en blanco inicial de la línea del ancla contra la que se está
        // insertando — el comentario tiene que quedar a la misma columna que el código de al lado
        // (bug real, reportado 2026-07-22: código indentado + comentario pegado a la columna 0 se
        // veía "desalineado" en el editor).
        //
        // Formato: si el contenido propuesto es UNA sola línea (caso más común: "defined by X", una
        // asignación, etc.), queda condensado al lado del código, en una sola línea de comentario:
        //   // defined by AsignacionViajeId /* GxBrain Agente: X — sugerencia automática, agregar */
        // Si son 2+ líneas, se mantiene el formato anterior (línea de atribución + cada línea de
        // código comentada aparte) — pedido explícito del usuario (2026-07-22): condensar una sola
        // línea es más legible al lado del código; un bloque de varias líneas no entra "al lado".
        private static void AppendSuggestion(StringBuilder sb, CodeHunk hunk, string agentName, string indent)
        {
            var verb = GetVerb(hunk.Op);
            var contentLines = hunk.Op != HunkOperation.Delete ? NormalizeLines(hunk.Content) : new List<string>();
            var ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            if (contentLines.Count == 1)
            {
                sb.AppendLine($"{indent}// {contentLines[0]} /* {TagPrefix} {agentName} [{ts}] — sugerencia automática, {verb} */");
                return;
            }

            sb.AppendLine($"{indent}// {TagPrefix} {agentName} [{ts}] — sugerencia automática, {verb}:");
            foreach (var line in contentLines)
                sb.AppendLine(indent + "// " + line);
        }

        private static void AppendLines(StringBuilder sb, List<string> lines, int from, int to)
        {
            for (int i = from; i < to; i++)
                sb.AppendLine(lines[i]);
        }

        private static string GetIndent(string line)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;
            int i = 0;
            while (i < line.Length && (line[i] == ' ' || line[i] == '\t')) i++;
            return line.Substring(0, i);
        }

        // Match exacto por línea, ignorando solo diferencias de espacios/tabs al final de línea y
        // de '\r' — la indentación real (que sí importa para leer código GeneXus) nunca se toca.
        private static List<int> FindAllOccurrences(List<string> lines, List<string> anchor)
        {
            var result = new List<int>();
            if (anchor.Count == 0 || anchor.Count > lines.Count) return result;

            for (int i = 0; i <= lines.Count - anchor.Count; i++)
            {
                bool match = true;
                for (int j = 0; j < anchor.Count; j++)
                {
                    if (!string.Equals(lines[i + j].TrimEnd(), anchor[j].TrimEnd(), StringComparison.Ordinal))
                    {
                        match = false;
                        break;
                    }
                }
                if (match) result.Add(i);
            }
            return result;
        }

        private static List<string> NormalizeLines(string content)
        {
            if (content == null) return new List<string>();
            return content.Replace("\r\n", "\n").Split('\n').ToList();
        }
    }
}
