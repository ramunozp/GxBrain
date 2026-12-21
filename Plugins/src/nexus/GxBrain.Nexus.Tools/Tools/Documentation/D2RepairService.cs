using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Documentation
{
    /// <summary>
    /// Corre al final del pipeline, antes de renderizar: valida TODOS los diagramas D2 de una
    /// sola pasada ('d2 validate', sin LLM). Si no encuentra ningún error, no hace nada más. Si
    /// encuentra al menos uno roto, entra a un ciclo de hasta 3 pasadas: en cada pasada VALIDA
    /// PRIMERO y recién si esa validación confirma que sigue roto, le pide al LLM que lo corrija
    /// — nunca llama al LLM a ciegas. Lo que siga roto después de las 3 pasadas queda como
    /// bloque de texto plano con el error, visible para corrección manual.
    /// </summary>
    internal static class D2RepairService
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(D2RepairService));

        private const int MaxPasses = 3;

        // Mismo criterio que DocumentationPipeline.RunChunksParallel: cada diagrama roto de una
        // pasada es independiente de los demás, así que se corrigen todos a la vez en vez de uno
        // por uno — en una corrida real (2026-07-16, KB TravelAgency_GX16Course) se registraron
        // 109 intentos de reparación SECUENCIALES, la mayor causa de demora en KBs grandes con
        // muchos diagramas rotos. TaskCreationOptions.LongRunning crea un hilo DEDICADO por tarea
        // en vez de depender del ThreadPool común, que no inyecta hilos lo bastante rápido para
        // llamadas bloqueantes de varios segundos/minutos (mismo bug histórico ya documentado y
        // resuelto así en RunChunksParallel — sin esto, el "paralelo" termina corriendo
        // secuencial en la práctica).
        private const int RepairParallelDegree = 5;

        private static readonly Regex FencedD2Rx =
            new Regex("```d2(.*?)```", RegexOptions.Singleline);

        // El LLM a veces escribe el fence de apertura y el identificador de lenguaje en líneas
        // separadas ('```' solo, después 'd2' solo en la línea siguiente) en vez de '```d2'
        // pegado — MermaidNodeValidator.BlockRx / D2Validator.BlockRx exigen 'd2' inmediatamente
        // después de las comillas, así que ese bloque queda invisible para TODO el pipeline
        // (nunca se valida, nunca se repara, nunca se renderiza) y termina mostrándose como texto
        // de código plano en el visor (bug real 2026-07-16, KB TravelAgency_GX16Course, reporte
        // funcional, sección 'Actores y módulos funcionales' — el bloque de 'classes: { ui: {...'
        // apareció como texto suelto, no como diagrama). Se colapsa ANTES de cualquier otra cosa
        // — mismo criterio que RepairMissingOpeningFences tenía para Mermaid.
        private static readonly Regex SplitFenceRx =
            new Regex(@"```[ \t]*\r?\n[ \t]*d2[ \t]*\r?\n", RegexOptions.IgnoreCase);

        public static string Repair(ILlmRunner llm, SessionContext session, string model, string markdown,
            Action<string> onProgress = null)
        {
            if (string.IsNullOrEmpty(markdown)) return markdown;

            var current = SplitFenceRx.Replace(markdown, "```d2\n");
            // Causa raíz de la mayoría de los diagramas rotos: la paleta de colores es siempre la
            // misma pero se le pedía al LLM que la escribiera a mano — aquí se reemplaza por la
            // versión canónica ANTES de validar, así esa categoría entera de errores ("classes
            // must be declared at a board root scope", propiedades pegadas en la misma línea) no
            // llega ni a necesitar reparación (ver D2ClassesNormalizer).
            current = D2ClassesNormalizer.Normalize(current);
            // Otra causa recurrente de diagramas rotos: 'width'/'height' puesto a mano en un
            // contenedor (nodo con hijos adentro) — dagre (motor de layout default) no permite
            // fijar el tamaño de un contenedor, solo lo calcula él. Se saca ANTES de validar, para
            // cualquier objeto futuro que caiga en el mismo error (ver D2ContainerDimensionNormalizer).
            current = D2ContainerDimensionNormalizer.Normalize(current);
            var results = D2Validator.Validate(current);
            var broken = results.Where(r => !r.Ok).ToList();
            if (broken.Count == 0) return current;   // todo compila: no se gasta ni una llamada al LLM

            if (llm == null)
            {
                Log.Warn($"D2RepairService: {broken.Count} diagrama(s) rotos pero no hay LLM " +
                         "disponible para repararlos — quedan marcados como texto plano.");
                return MarkStillBroken(current, broken);
            }

            var totalRepaired = 0;
            for (int pass = 0; pass < MaxPasses; pass++)
            {
                // broken ya viene de una validación real (la de antes del bucle en pass=0, o la
                // del final de la pasada anterior) — nunca se llama al LLM sin haber validado
                // primero que ese bloque puntual sigue roto. Dentro de la MISMA pasada, todos los
                // diagramas rotos son independientes entre sí — se corrigen en paralelo (acotado a
                // RepairParallelDegree a la vez) y recién se aplican todos los resultados juntos,
                // en orden descendente de StartIndex (igual que antes) para que reemplazar uno no
                // corra los índices de los demás.
                onProgress?.Invoke($"reparando diagramas D2 (pasada {pass + 1}/{MaxPasses}): " +
                                    $"{broken.Count} roto(s), hasta {RepairParallelDegree} en paralelo…");
                var ordered = broken.OrderByDescending(x => x.StartIndex).ToList();
                var fixedBlocks = new string[ordered.Count];
                using (var throttle = new SemaphoreSlim(RepairParallelDegree))
                {
                    var tasks = new Task[ordered.Count];
                    for (int idx = 0; idx < ordered.Count; idx++)
                    {
                        var i = idx;
                        throttle.Wait();
                        tasks[i] = Task.Factory.StartNew(() =>
                        {
                            try { fixedBlocks[i] = AskLlmToFix(llm, session, model, ordered[i], pass); }
                            finally { throttle.Release(); }
                        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                    }
                    Task.WaitAll(tasks);
                }

                var fixedThisPass = 0;
                for (int i = 0; i < ordered.Count; i++)
                {
                    if (fixedBlocks[i] == null) continue;
                    var b = ordered[i];
                    current = current.Substring(0, b.StartIndex) + fixedBlocks[i] +
                               current.Substring(b.StartIndex + b.Length);
                    totalRepaired++;
                    fixedThisPass++;
                }

                results = D2Validator.Validate(current);
                broken = results.Where(r => !r.Ok).ToList();
                onProgress?.Invoke($"pasada {pass + 1}/{MaxPasses} terminada: {fixedThisPass} " +
                                    $"corregido(s), {broken.Count} siguen roto(s)…");
                if (broken.Count == 0) break;
            }

            if (broken.Count > 0)
            {
                onProgress?.Invoke($"{broken.Count} diagrama(s) no se pudieron reparar tras " +
                                   $"{MaxPasses} pasadas — quedan marcados con el error en el reporte.");
                current = MarkStillBroken(current, broken);
            }

            Log.Info($"D2RepairService: {totalRepaired} intento(s) de reparación, " +
                     $"{broken.Count} diagrama(s) sin poder reparar tras {MaxPasses} pasada(s).");
            return current;
        }

        private static string MarkStillBroken(string markdown, System.Collections.Generic.List<D2BlockResult> stillBroken)
        {
            var current = markdown;
            foreach (var b in stillBroken.OrderByDescending(x => x.StartIndex))
            {
                var note = "> ⚠️ **Diagrama no se pudo reparar automáticamente.** Error de D2: " +
                           (b.Error ?? "desconocido").Replace("\n", " ").Trim() + "\n\n" +
                           "```text\n" + b.Code.Trim() + "\n```";
                current = current.Substring(0, b.StartIndex) + note +
                           current.Substring(b.StartIndex + b.Length);
            }
            return current;
        }

        private static string AskLlmToFix(ILlmRunner llm, SessionContext session, string model,
            D2BlockResult block, int pass)
        {
            try
            {
                var prompt =
                    "Este bloque D2 (d2lang) tiene un error de sintaxis y no compila. Error real " +
                    "del compilador D2: " + block.Error + "\n\n" +
                    "Código actual:\n```d2" + block.Code + "```\n\n" +
                    "Devuelve EXCLUSIVAMENTE el bloque corregido entre ```d2 y ```, sin " +
                    "explicaciones antes ni después, conservando el contenido/significado " +
                    "original — corrige SOLO la sintaxis rota. PROHIBIDO convertir la " +
                    "explicación del error en nodos/cajas/texto del propio diagrama (bug real: " +
                    "un diagrama terminó mostrando cajas con el texto 'en D2 no se pueden poner " +
                    "múltiples pares clave-valor...' en vez del diagrama original) — el diagrama " +
                    "debe seguir representando lo mismo que representaba antes del error.";

                var opts = new LlmRunOptions
                {
                    SessionId = (session?.SessionId ?? "docs") + "::d2-repair-" + block.Index + "-" + pass,
                    AgentType = null,
                    Model = model,
                    Purpose = "d2-repair",
                };

                var resp = llm.Run(opts, prompt);
                var text = resp?.Explanation;
                if (string.IsNullOrWhiteSpace(text)) return null;

                var m = FencedD2Rx.Match(text);
                var inner = m.Success ? m.Groups[1].Value : text.Trim();

                // PROHIBIDO en el prompt no alcanza: verificado 2026-07-16 (reporte funcional,
                // KB TravelAgency_GX16Course, "Reasignación masiva de atracciones a nueva
                // categoría", funcional_diagrama_15.svg) que el modelo IGNORÓ esa instrucción y
                // devolvió de nuevo un diagrama-explicación, sintácticamente válido (compila) pero
                // semánticamente vacío. Chequeo estructural, no confiado al modelo: un texto/label
                // de más de 120 caracteres es casi seguro una oración explicando el error, no una
                // etiqueta real de diagrama (las reales son frases cortas) — se rechaza el intento
                // y se cuenta como sigue roto, para que MarkStillBroken lo deje como texto plano en
                // vez de un diagrama con contenido inventado.
                if (LooksLikeExplanationHijack(inner))
                {
                    Log.Warn($"D2RepairService: descartada la corrección del diagrama {block.Index} " +
                             "(pass " + pass + ") — el texto devuelto parece una explicación del error, " +
                             "no el diagrama original.");
                    return null;
                }

                return "```d2" + inner + "```";
            }
            catch (Exception ex)
            {
                Log.Warn($"D2RepairService: falló la corrección del diagrama {block.Index}. {ex.Message}");
                return null;
            }
        }

        private static readonly Regex QuotedLabelRx = new Regex("\"([^\"]*)\"", RegexOptions.Singleline);
        private const int MaxPlausibleLabelLength = 120;

        private static bool LooksLikeExplanationHijack(string d2Code)
        {
            if (string.IsNullOrEmpty(d2Code)) return false;
            foreach (Match m in QuotedLabelRx.Matches(d2Code))
                if (m.Groups[1].Value.Length > MaxPlausibleLabelLength) return true;
            return false;
        }
    }
}
