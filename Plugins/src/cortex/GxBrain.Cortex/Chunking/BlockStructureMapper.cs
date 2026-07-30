using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using GxBrain.Logging;

namespace GxBrain.Cortex.Chunking
{
    // Qué part de GeneXus se está mapeando — cada una usa una estrategia de reconocimiento distinta
    // (ver CURRENT_TASK_SPEC.md §3.1).
    public enum GxPartKind { Source, Events, Rules }

    // Parser de texto puro (sin dependencia del SDK Artech): dado el contenido de una part GeneXus
    // ya leída (get_source_part/get_rules_part/get_events_part), identifica sus bloques lógicos y
    // el rango de líneas de cada uno. Nunca toca la KB ni hace I/O — analiza el string que ya se
    // tiene en memoria. Usado por ChunkPlanner (Paso 1) y BlockAssembler (Motor de Costura).
    //
    // Limitación conocida de la v1 (documentada, no oculta — CURRENT_TASK_SPEC.md §3.6): solo
    // distingue un nivel de anidamiento (Sub > For Each, por ejemplo). Un tercer nivel de
    // anidamiento no genera un bloque propio — sus líneas quedan cubiertas por el bloque de nivel 2
    // que lo contiene, y el balanceo de aperturas/cierres a esa profundidad se resuelve con un
    // contador genérico (no distingue el tipo exacto de construcción en profundidad 3+).
    public static class BlockStructureMapper
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(BlockStructureMapper));

        private sealed class BlockRule
        {
            public CodeBlockKind Kind;
            public Regex Open;
            public Regex Close;
        }

        // Orden no importa para el matching (cada línea se prueba contra todas), pero sí para
        // legibilidad. Todas ancladas a inicio de línea (tolerante a indentación con \s*).
        private static readonly BlockRule[] SourceLikeRules =
        {
            new BlockRule { Kind = CodeBlockKind.Sub,     Open = new Regex(@"^\s*Sub\s+['""]", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                                                            Close = new Regex(@"^\s*EndSub\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
            new BlockRule { Kind = CodeBlockKind.Event,   Open = new Regex(@"^\s*Event\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                                                            Close = new Regex(@"^\s*EndEvent\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
            new BlockRule { Kind = CodeBlockKind.ForEach, Open = new Regex(@"^\s*For\s+Each\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                                                            Close = new Regex(@"^\s*EndFor\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
            new BlockRule { Kind = CodeBlockKind.DoCase,  Open = new Regex(@"^\s*Do\s+Case\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                                                            Close = new Regex(@"^\s*EndCase\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
            new BlockRule { Kind = CodeBlockKind.If,      Open = new Regex(@"^\s*If\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
                                                            Close = new Regex(@"^\s*End\s*If\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        };

        private static readonly Regex SubNameRegex   = new Regex(@"Sub\s+['""]([^'""]*)['""]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex EventNameRegex = new Regex(@"Event\s+(?:['""]([^'""]*)['""]|(\S+))", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static BlockIndex Map(string content, GxPartKind partKind)
        {
            content = content ?? string.Empty;
            var lines = GxLineText.SplitLines(content);

            var blocks = partKind == GxPartKind.Rules
                ? MapRules(lines)
                : MapSourceLike(lines);

            return new BlockIndex(blocks, content, lines.Length);
        }

        // ── SourcePart / EventsPart: máquina de estados con pila de bloques abiertos ──────────────

        private static List<CodeBlock> MapSourceLike(string[] lines)
        {
            var blocks = new List<CodeBlock>();
            // (índice en 'blocks', kind) de los bloques abiertos, en orden de apertura.
            var stack = new List<(int idx, CodeBlockKind kind)>();
            int skipDepth = 0;
            int looseStart = 1;

            for (int i = 0; i < lines.Length; i++)
            {
                int lineNum = i + 1;
                var line = lines[i];

                var closeRule = MatchClose(line);
                if (closeRule != null)
                {
                    if (skipDepth > 0)
                    {
                        skipDepth--;
                        continue;
                    }
                    if (stack.Count > 0)
                    {
                        var top = stack[stack.Count - 1];
                        if (top.kind != closeRule.Value.Kind)
                        {
                            // Best-effort: cierre de un tipo distinto al que está en el tope de la pila
                            // (código con anidamiento irregular, o construcción que este mapper no
                            // reconoce del todo). No se rompe el parseo — se ignora este cierre y se
                            // sigue, dejando el bloque abierto hasta que aparezca un cierre que matchee.
                            Log.Warn($"[BlockStructureMapper] Línea {lineNum}: cierre '{closeRule.Value.Kind}' no coincide con el bloque abierto '{top.kind}' — ignorado (mismatch de anidamiento).");
                            continue;
                        }
                        stack.RemoveAt(stack.Count - 1);
                        var open = blocks[top.idx];
                        blocks[top.idx] = new CodeBlock(open.Kind, open.Label, open.StartLine, lineNum, open.ParentIndex);
                        if (stack.Count == 0) looseStart = lineNum + 1;
                        continue;
                    }
                    // Cierre sin apertura correspondiente — código con sintaxis irregular o comentado a
                    // medias. Se ignora la línea, no se aborta el mapeo completo.
                    Log.Warn($"[BlockStructureMapper] Línea {lineNum}: '{closeRule.Value.Kind}' de cierre sin bloque abierto — ignorado.");
                    continue;
                }

                var openRule = MatchOpen(line);
                if (openRule != null)
                {
                    if (stack.Count >= 2)
                    {
                        // Tercer nivel de anidamiento en adelante: no genera bloque propio (limitación
                        // de la v1, documentada en CURRENT_TASK_SPEC.md §3.6) — solo se cuenta para
                        // poder balancear su cierre más adelante sin desalinear la pila real.
                        skipDepth++;
                        continue;
                    }

                    if (stack.Count == 0)
                    {
                        // Cierra el tramo suelto (Loose) que venía acumulándose antes de este bloque.
                        if (looseStart <= lineNum - 1)
                            blocks.Add(new CodeBlock(CodeBlockKind.Loose, null, looseStart, lineNum - 1));
                    }

                    int? parentIdx = stack.Count == 1 ? stack[0].idx : (int?)null;
                    var label = ExtractLabel(openRule.Value.Kind, line);
                    var idx = blocks.Count;
                    blocks.Add(new CodeBlock(openRule.Value.Kind, label, lineNum, lineNum, parentIdx));
                    stack.Add((idx, openRule.Value.Kind));
                    continue;
                }
            }

            // Cola del archivo: bloque(s) que quedaron sin cerrar (código con sintaxis inválida/a
            // medio comentar) se cierran igual al final del archivo — best-effort, nunca se deja un
            // bloque sin EndLine (rompería la garantía de cobertura 100% del archivo).
            while (stack.Count > 0)
            {
                var top = stack[stack.Count - 1];
                stack.RemoveAt(stack.Count - 1);
                var open = blocks[top.idx];
                Log.Warn($"[BlockStructureMapper] Bloque '{open}' nunca cerró — se cierra al final del archivo (línea {lines.Length}).");
                blocks[top.idx] = new CodeBlock(open.Kind, open.Label, open.StartLine, lines.Length, open.ParentIndex);
                looseStart = lines.Length + 1;
            }

            if (looseStart <= lines.Length)
                blocks.Add(new CodeBlock(CodeBlockKind.Loose, null, looseStart, lines.Length));

            blocks.Sort((a, b) => a.StartLine.CompareTo(b.StartLine));
            return blocks;
        }

        private static (CodeBlockKind Kind, BlockRule Rule)? MatchOpen(string line)
        {
            foreach (var rule in SourceLikeRules)
                if (rule.Open.IsMatch(line)) return (rule.Kind, rule);
            return null;
        }

        private static (CodeBlockKind Kind, BlockRule Rule)? MatchClose(string line)
        {
            foreach (var rule in SourceLikeRules)
                if (rule.Close.IsMatch(line)) return (rule.Kind, rule);
            return null;
        }

        private static string ExtractLabel(CodeBlockKind kind, string line)
        {
            switch (kind)
            {
                case CodeBlockKind.Sub:
                    var subMatch = SubNameRegex.Match(line);
                    return subMatch.Success ? subMatch.Groups[1].Value : null;
                case CodeBlockKind.Event:
                    var evtMatch = EventNameRegex.Match(line);
                    if (!evtMatch.Success) return null;
                    return evtMatch.Groups[1].Success ? evtMatch.Groups[1].Value : evtMatch.Groups[2].Value;
                default:
                    return null;
            }
        }

        // ── RulesPart: cada sentencia terminada en ';' es su propia unidad atómica ────────────────

        private static List<CodeBlock> MapRules(string[] lines)
        {
            var blocks = new List<CodeBlock>();
            int? stmtStart = null;
            int looseStart = 1;

            for (int i = 0; i < lines.Length; i++)
            {
                int lineNum = i + 1;
                var trimmed = StripTrailingComment(lines[i]).TrimEnd();

                if (stmtStart == null)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue; // línea en blanco antes de la próxima regla: queda en el tramo Loose
                    if (looseStart <= lineNum - 1)
                        blocks.Add(new CodeBlock(CodeBlockKind.Loose, null, looseStart, lineNum - 1));
                    stmtStart = lineNum;
                }

                if (trimmed.EndsWith(";"))
                {
                    blocks.Add(new CodeBlock(CodeBlockKind.Rule, null, stmtStart.Value, lineNum));
                    stmtStart = null;
                    looseStart = lineNum + 1;
                }
            }

            if (stmtStart != null)
            {
                // Regla sin ';' de cierre (archivo cortado o sintaxis inválida) — se cierra igual al
                // final, best-effort, mismo criterio que MapSourceLike.
                Log.Warn($"[BlockStructureMapper] RulesPart: sentencia iniciada en línea {stmtStart} nunca terminó en ';' — cerrada al final del archivo.");
                blocks.Add(new CodeBlock(CodeBlockKind.Rule, null, stmtStart.Value, lines.Length));
                looseStart = lines.Length + 1;
            }

            if (looseStart <= lines.Length)
                blocks.Add(new CodeBlock(CodeBlockKind.Loose, null, looseStart, lines.Length));

            blocks.Sort((a, b) => a.StartLine.CompareTo(b.StartLine));
            return blocks;
        }

        private static string StripTrailingComment(string line)
        {
            var idx = line.IndexOf("//", StringComparison.Ordinal);
            return idx >= 0 ? line.Substring(0, idx) : line;
        }
    }
}
