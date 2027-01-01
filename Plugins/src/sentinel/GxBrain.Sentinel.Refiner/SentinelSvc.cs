using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Cortex.Context;
using GxBrain.Logging;
using GxBrain.Sentinel.Execution;
using Newtonsoft.Json;

namespace GxBrain.Sentinel
{
    /// <summary>
    /// Corrector (no validador): entra solo cuando DryRun falla. Un único GenericExpert con
    /// rule-sets por tipo cargados como data (plan §7.4 — NO clases de experto dedicadas).
    /// Loop máx 5 ciclos (antes 3): valida (DryRun) → si falla, pide al LLM que corrija con el error
    /// real de GeneXus → re-valida. Además de MaxCycles, un watchdog de tiempo TOTAL (MaxTotalDuration,
    /// default 6 min) acota todo el Refine() completo — el timeout HTTP por request (OpenCodeHttpClient)
    /// no alcanza a cortar un ciclo largo o varias correcciones anidadas; el watchdog sí. El corte por
    /// watchdog se distingue SIEMPRE de la cancelación manual del usuario (botón "Detener"): un corte
    /// por tiempo máximo devuelve RefinerResult{IsValid=false} con motivo "watchdog", nunca lanza
    /// OperationCanceledException — esa excepción queda reservada exclusivamente para la cancelación
    /// real del usuario, tal como se comportaba antes de este cambio.
    /// Observabilidad obligatoria: loguea { objectType, cyclesUsed, success, gxError, ruleSet }.
    /// </summary>
    public class SentinelSvc : IGxRefinerService
    {
        private static readonly GxLogger Log = GxLogger.For<SentinelSvc>();

        // Atacar la causa raíz de que el modelo escriba código que GeneXus rechaza (en vez de solo
        // manejar mejor el fallo): más ciclos de intento antes de rendirse. Cada ciclo trae el error
        // REAL de GeneXus, así que más ciclos = más oportunidades de que el modelo aprenda del error
        // real dentro de la misma conversación.
        private const int MaxCycles = 5;   // valor interno, no visible al LLM (antes 3)

        // Watchdog de tiempo TOTAL del ciclo de corrección (D4/C6) — acota Refine() completo, no solo
        // el timeout por request HTTP individual (que ya existe en OpenCodeHttpClient). Vive en el
        // camino del agente (que desde esta corrida usa su propio OpenCodeHttpClient dedicado, ver D1),
        // así que no comparte ni limita los tiempos del chat interactivo.
        private readonly TimeSpan _maxTotalDuration;
        private const int DefaultMaxTotalDurationSeconds = 360; // 6 minutos

        private readonly ILlmRunner _llm;
        private readonly DryRunEngine _dryRun;
        private readonly IKnowledgeLoader _knowledge;   // RAG + skills por tipo, para corregir con conocimiento real
        private readonly IKbMemoryAccessor _kbMemory;   // objeto en foco + relaciones de 1er nivel (acotado)

        // Tope de tamaño del RAG/skill que se inyecta al corregir (para no inflar el prompt del corrector).
        private const int KnowledgeCharCap = 4000;

        // Rule-sets por TIPO (data, no clases). Hint que se inyecta al corregir según el objeto en foco.
        private static readonly Dictionary<string, string> RuleSets =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Transaction", "Transaction: PK estándar {Nombre}Id. Atributos con prefijo del objeto. Rules: Parm(), Error(), Msg(), triggers. Verifica atributos existentes antes de usar." },
            { "Procedure",   "Procedure: Parm() con in:/out:. For each ... EndFor. Variables declaradas antes de usar. SDT colección new()→Add()." },
            { "WebPanel",    "WebPanel: events (Start, Refresh, Load), no tiene SourcePart. Variables y grids declarados. Usar &var." },
            { "Panel",       "Panel: events y form. No SourcePart." },
            { "SDT",         "SDT: items y colecciones. Tipos base correctos. Colección → new()/Add()." },
        };

        public SentinelSvc(ILlmRunner llm, DryRunEngine dryRun, IKnowledgeLoader knowledge = null, IKbMemoryAccessor kbMemory = null,
            TimeSpan? maxTotalDuration = null)
        {
            _llm       = llm    ?? throw new ArgumentNullException(nameof(llm));
            _dryRun    = dryRun ?? throw new ArgumentNullException(nameof(dryRun));
            _knowledge = knowledge;   // opcional: si viene, el corrector usa el RAG/skill real del tipo
            _kbMemory  = kbMemory;    // opcional: si viene, cada ciclo de corrección recibe el objeto en foco + relaciones
            _maxTotalDuration = maxTotalDuration ?? TimeSpan.FromSeconds(DefaultMaxTotalDurationSeconds); // D4/C6
        }

        public RefinerResult Refine(SessionContext session, string llmResponse, string objectType, string model = null,
            Action<string> onProgress = null, DryRunResult knownFailedDryRun = null, string kbLimitsHint = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = new RefinerResult { CorrectedResponse = llmResponse, IsValid = false };
            var ruleSet = RuleSetFor(objectType);
            string current = llmResponse;
            string lastError = null;
            string previousErrorText = null;
            // Se pasa al SIGUIENTE ValidateStrong como 'previousResult' — permite saltear grupos
            // (objetos) cuyas acciones no cambiaron entre este ciclo y el anterior, en vez de recrear
            // y destruir su sandbox de nuevo. Ver comentario en DryRunEngine.ValidateStrong.
            DryRunResult previousDry = null;
            // true una vez que ya se forzó el intento de "última chance" (comentar en vez de reescribir)
            // por error repetido — ver más abajo.
            bool forcedEarlyFinal = false;
            // Best-effort: onProgress es un push a la UI, nunca debe tumbar el corrector si el panel
            // ya no existe o falla al renderizar.
            void Report(string text) { try { onProgress?.Invoke(text); } catch (Exception ex) { Log.Warn("[Sentinel] onProgress falló: " + ex.Message); } }

            // Watchdog de tiempo TOTAL (D4/C6): dos CancellationTokenSource distintos, uno enlazado.
            // (a) cancellationToken: el del usuario (botón "Detener"), tal cual llega hoy.
            // (b) watchdogCts: dispara solo si se supera MaxTotalDuration sin que nadie más cancele.
            // linkedCts.Token combina ambos y es el que se pasa a ValidateStrong/AskLlmToCorrect en
            // TODOS los puntos — así cualquiera de los dos corta la operación en vuelo. El origen real
            // del corte se distingue DESPUÉS, consultando cada CTS por separado (ver 'ClassifyCancel'
            // más abajo): nunca se mezcla un motivo con el otro.
            using (var watchdogCts = new CancellationTokenSource(_maxTotalDuration))
            using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, watchdogCts.Token))
            {
                // true si el corte fue por watchdog (tiempo máximo) y NO por cancelación del usuario —
                // única condición que distingue "watchdog" de "cancelación de usuario" en los TRES
                // puntos de cancelación de este método (D4/C6, invariante obligatorio).
                bool IsWatchdogCut() => watchdogCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested;

                RefinerResult BuildWatchdogResult(int cyclesUsed)
                {
                    result.CyclesUsed = cyclesUsed;
                    result.IsValid = false;
                    result.CorrectedResponse = current;
                    var motivo = "watchdog: se superó el tiempo máximo de corrección (" + _maxTotalDuration.TotalSeconds + "s).";
                    result.Errors.Add(motivo);
                    LogObservability(objectType, cyclesUsed, false, motivo, ruleSet);
                    Log.Warn($"[Sentinel] Watchdog: se superó MaxTotalDuration ({_maxTotalDuration.TotalSeconds}s) — corte limpio, sin cancelar como si fuera el usuario.");
                    return result;
                }

                for (int cycle = 1; cycle <= MaxCycles; cycle++)
                {
                    // Punto 1 (D4/C6): distinguir corte por watchdog de cancelación de usuario ANTES de
                    // decidir qué hacer. Si el usuario canceló, mantener EXACTAMENTE el comportamiento de
                    // siempre (ThrowIfCancellationRequested re-lanza). Si fue el watchdog, cortar limpio
                    // sin lanzar excepción — el llamador recibe RefinerResult{IsValid=false}, no una
                    // OperationCanceledException que se interpretaría como cancelación manual.
                    if (IsWatchdogCut())
                        return BuildWatchdogResult(cycle);
                    // Botón "Detener" del usuario: cortar AQUÍ, al inicio de cada ciclo, es lo que evita que
                    // un plan de varios objetos siga corriendo ciclo tras ciclo (DryRun + LLM) aunque ya se
                    // haya pedido cancelar — antes solo se detectaba una cancelación si justo caía DENTRO de
                    // una llamada al LLM en curso.
                    cancellationToken.ThrowIfCancellationRequested();
                    result.CyclesUsed = cycle;

                var actions = ExtractActions(current);
                if (actions.Count == 0)
                {
                    // Sin actions que validar → se considera válido (respuesta informativa).
                    result.IsValid = true;
                    result.CorrectedResponse = current;
                    LogObservability(objectType, cycle, true, null, ruleSet);
                    return result;
                }

                // Ciclo 1 sobre la respuesta ORIGINAL (todavía sin ninguna corrección aplicada): el
                // llamador ya corrió ValidateStrong sobre estas mismas actions hace un instante para
                // decidir si hacía falta corregir — reusar ese resultado en vez de repetir la creación
                // del temporal + clonado de atributos/niveles/rules/events desde cero (bug de
                // performance real, reproducido en el log: la MISMA validación completa corría dos
                // veces seguidas, ~20s perdidos, garantizado el mismo resultado ambas veces).
                DryRunResult dry;
                if (cycle == 1 && knownFailedDryRun != null && ReferenceEquals(current, llmResponse))
                {
                    dry = knownFailedDryRun;
                }
                else
                {
                    // Punto 4 (D4/C6, cuarto punto de propagación — corrección tras rechazo del gate de
                    // revisión final): este ValidateStrong SÍ recibe linkedCts.Token y SÍ puede lanzar
                    // OperationCanceledException si el watchdog corta en vuelo — a diferencia de
                    // AskLlmToCorrect (ILlmRunner.Run no recibe el token), aquí el corte por watchdog es
                    // real y alcanzable (reproducido empíricamente por QA). Mismo mecanismo que los otros
                    // tres puntos: clasificar antes de decidir si se propaga o se corta limpio.
                    try
                    {
                        dry = _dryRun.ValidateStrong(session, actions, previousDry, linkedCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        if (IsWatchdogCut())
                            return BuildWatchdogResult(cycle);
                        Log.Info("[Sentinel] Corrección cancelada por el usuario (durante ValidateStrong).");
                        throw;
                    }
                }
                previousDry = dry;
                if (dry.Executable)
                {
                    result.IsValid = true;
                    result.CorrectedResponse = current;
                    result.FinalDryRun = dry;
                    LogObservability(objectType, cycle, true, null, ruleSet);
                    // cycle > 1 → esto validó recién DESPUÉS de al menos una corrección real. 'lastError'
                    // todavía tiene el error del ciclo anterior que la disparó — condensar en una regla
                    // general (no el caso puntual) para que sirva en pedidos futuros similares.
                    if (cycle > 1 && !string.IsNullOrWhiteSpace(lastError))
                        TryRecordLearnedRule(session, objectType, lastError, current, model);
                    return result;
                }

                lastError = string.Join(" | ", dry.Errores);

                // Detección de estancamiento por ERROR REPETIDO (distinta de 'stagnant' más abajo, que
                // compara acciones idénticas): si GeneXus devuelve EXACTAMENTE el mismo error que el
                // ciclo anterior, aunque el LLM haya cambiado el código, la corrección previa no atacó
                // la causa real — insistir con más ciclos completos (cada uno una llamada LLM de
                // decenas de segundos) no tiene chance real de converger distinto. Ya se forzó el
                // intento de "última chance" un ciclo atrás (forcedEarlyFinal) y GeneXus lo sigue
                // rechazando → rendirse AQUÍ, sin gastar otra corrección completa. Bug de performance
                // real, reproducido (DespachoCamion/GuardarDespachoCamion, 2026-07-18): el mismo error
                // "Invalid attribute" se repitió 2+ ciclos seguidos sin ninguna chance real de cambiar.
                if (forcedEarlyFinal)
                {
                    Log.Warn($"[Sentinel] Ciclo {cycle}: el intento final forzado (ciclo anterior) tampoco " +
                             $"corrigió el error — sigue igual: {Truncate(lastError, 160)}. Sin más ciclos.");
                    break;
                }

                bool sameErrorAsPreviousCycle = previousErrorText != null
                    && string.Equals(lastError, previousErrorText, StringComparison.Ordinal);
                previousErrorText = lastError;

                // Pedido explícito: que quede trazado en el log EXACTAMENTE qué se mandó a validar, qué
                // rechazó GeneXus y por qué — 'actions' es lo que se acaba de mandar (ExtractActions de
                // 'current'), 'lastError' es la razón real devuelta por GeneXus (dry.Errores, ya trae
                // TEXTO INTENTADO + DETALLE DE GENEXUS desde el tool que hizo el Save real).
                Log.Warn($"[Sentinel] Ciclo {cycle}: DryRun falló. Acciones enviadas: " +
                         JsonConvert.SerializeObject(actions, Formatting.None) +
                         $" | Razón de GeneXus: {lastError}. Pidiendo corrección al LLM.");
                Report($"Corrigiendo (ciclo {cycle}/{MaxCycles}) — GeneXus rechazó: {Truncate(lastError, 160)}");

                string beforeCorrection = current;
                // Si el error se repitió, forzar YA la instrucción de "última chance" (comentar en vez
                // de reescribir) en vez de esperar a MaxCycles — es la misma instrucción que se usaría
                // en el último ciclo natural, solo que más temprano, porque ya sabemos que reescribir
                // "a ciegas" una vez más no funcionó.
                bool isLastCycle = cycle == MaxCycles || sameErrorAsPreviousCycle;
                try
                {
                    current = AskLlmToCorrect(session, current, objectType, ruleSet, lastError, model, isLastCycle, kbLimitsHint);
                    result.Corrections.Add(sameErrorAsPreviousCycle && cycle != MaxCycles
                        ? $"Ciclo {cycle}: mismo error de GeneXus que el ciclo anterior — forzado intento final (comentar) sin agotar los ciclos restantes."
                        : $"Ciclo {cycle}: corregido contra '{Truncate(lastError, 120)}'.");
                    if (sameErrorAsPreviousCycle) forcedEarlyFinal = true;
                }
                catch (OperationCanceledException)
                {
                    // Punto 2 (D4/C6): distinguir origen ANTES de decidir. AskLlmToCorrect hoy no recibe
                    // el token enlazado (ILlmRunner.Run no tiene parámetro CancellationToken, verificado
                    // contra la interfaz real) — en la práctica esta excepción solo puede venir de una
                    // cancelación real de sesión (CancelRun, botón "Detener"), nunca del watchdog. Se
                    // mantiene la clasificación de todos modos (defensiva, sin costo) para no romper la
                    // invariante si algún día el token se propaga hasta aquí.
                    if (IsWatchdogCut())
                        return BuildWatchdogResult(cycle);
                    // Botón "Detener" del usuario, no un fallo de corrección — dejar que se propague tal
                    // cual, así el llamador (GxBrainCoordinator) lo distingue de un error real del LLM y
                    // muestra "cancelado" en vez de "el corrector falló".
                    Log.Info("[Sentinel] Corrección cancelada por el usuario.");
                    throw;
                }
                catch (Exception ex)
                {
                    Log.Error("[Sentinel] Falló la corrección del LLM.", ex);
                    result.Errors.Add(ex.Message);
                    break;
                }

                // Chequeo defensivo tras un AskLlmToCorrect que puede haber tardado minutos: si el
                // watchdog se cumplió MIENTRAS esa llamada estaba en vuelo (Run() no es cancelable en
                // vivo, ver comentario arriba), cortar AQUÍ antes de gastar otro ciclo completo — no deja
                // que el corte se note recién en la SIGUIENTE vuelta del for.
                if (IsWatchdogCut())
                    return BuildWatchdogResult(cycle);

                // Detección de estancamiento — bug real reproducido (Factura/'Prompt(WPSeleccionClientes,
                // ClienteId)'): el LLM devolvía LAS MISMAS acciones, cycle tras cycle, contra el mismo
                // error de GeneXus ('WPSeleccionClientes' no existe como Program invocable). Sin esta
                // detección, Sentinel agotaba los 5 ciclos completos reintentando un texto que YA se sabía
                // rechazado, quemando hasta ~700s por ciclo (520s+2×90s de timeout) sin ningún progreso —
                // los cuelgues de 20+ minutos reportados. Si la corrección es idéntica a lo que se acaba
                // de rechazar, seguir pidiendo lo mismo no va a cambiar el resultado.
                bool stagnant = ActionsEqual(current, beforeCorrection);
                if (stagnant)
                {
                    Log.Warn($"[Sentinel] Ciclo {cycle}: la corrección del LLM es IDÉNTICA a la respuesta ya " +
                             "rechazada (mismas acciones). Reintentar contra el mismo error no va a cambiar nada.");
                    if (!isLastCycle)
                    {
                        // Todavía no se probó la instrucción de "última chance" (comentar en vez de
                        // reescribir) — vale la pena UN intento más con esa instrucción explícita antes
                        // de rendirse, pero sin gastar los ciclos intermedios que ya sabemos que van a
                        // repetir lo mismo.
                        Log.Warn("[Sentinel] Forzando intento final ('comentar si no se puede arreglar') " +
                                 "sin agotar los ciclos restantes.");
                        Report("El modelo repitió el mismo código rechazado — forzando último intento (comentar en vez de reescribir).");
                        try
                        {
                            current = AskLlmToCorrect(session, current, objectType, ruleSet, lastError, model, isLastCycle: true, kbLimitsHint: kbLimitsHint);
                            result.Corrections.Add("Intento final forzado tras detectar estancamiento (corrección idéntica).");
                        }
                        catch (OperationCanceledException)
                        {
                            // Punto 2 (D4/C6, segunda ocurrencia — mismo patrón): clasificar antes de
                            // decidir. Ver comentario en el catch equivalente más arriba en este método.
                            if (IsWatchdogCut())
                                return BuildWatchdogResult(cycle);
                            Log.Info("[Sentinel] Corrección cancelada por el usuario.");
                            throw;
                        }
                        catch (Exception ex)
                        {
                            Log.Error("[Sentinel] Falló el intento final forzado.", ex);
                            result.Errors.Add(ex.Message);
                        }
                        // Mismo chequeo defensivo que tras la corrección normal (ver más arriba).
                        if (IsWatchdogCut())
                            return BuildWatchdogResult(cycle);
                    }
                    break;
                }
            }

                // Última chance: en el ciclo final se le pidió al LLM que, si no podía arreglar la línea
                // problemática, la comentara con una explicación en vez de perder la funcionalidad en
                // silencio. Si eso pasó, el resto del código (lo que sí funciona) puede validar ahora.
                // Punto 3 (D4/C6): este bloque, POSTERIOR al lazo, NO tenía ningún try/catch — un corte
                // por watchdog durante el ValidateStrong final salía de Refine() sin clasificar y el
                // llamador lo interpretaba como cancelación de usuario (segundo motivo de rechazo del
                // gate de diseño de esta corrida). Se cierra con el mismo mecanismo de clasificación.
                var finalActions = ExtractActions(current);
                if (finalActions.Count > 0)
                {
                    // (a) Reemplaza el ThrowIfCancellationRequested a secas: clasificar ANTES de decidir.
                    if (IsWatchdogCut())
                        return BuildWatchdogResult(result.CyclesUsed);
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        // (b) ValidateStrong final con el token ENLAZADO (linkedCts.Token), rodeado de un
                        // try/catch que aplica la MISMA clasificación — sin este catch, un corte por
                        // watchdog durante este intento final propagaría OperationCanceledException fuera
                        // de Refine() sin clasificar (el defecto exacto que D4/C6 cierra).
                        var finalDry = _dryRun.ValidateStrong(session, finalActions, previousDry, linkedCts.Token);
                        if (finalDry.Executable)
                        {
                            result.IsValid = true;
                            result.CorrectedResponse = current;
                            result.FinalDryRun = finalDry;
                            result.Corrections.Add("Línea(s) problemática(s) comentada(s) con explicación — el resto del plan se aplica igual.");
                            LogObservability(objectType, result.CyclesUsed, true, null, ruleSet);
                            return result;
                        }
                        lastError = string.Join(" | ", finalDry.Errores);
                    }
                    catch (OperationCanceledException)
                    {
                        if (IsWatchdogCut())
                            return BuildWatchdogResult(result.CyclesUsed);
                        // Cancelación real del usuario en el intento final — mismo comportamiento que
                        // siempre tuvo el resto del método: se re-lanza tal cual.
                        Log.Info("[Sentinel] Intento final cancelado por el usuario.");
                        throw;
                    }
                }

                // Agotó los ciclos sin validar.
                result.IsValid = false;
                result.CorrectedResponse = current;
                if (!string.IsNullOrEmpty(lastError)) result.Errors.Add(lastError);
                LogObservability(objectType, result.CyclesUsed, false, lastError, ruleSet);
                return result;
            } // using linkedCts / using watchdogCts (D4/C6)
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private string AskLlmToCorrect(SessionContext session, string current, string objectType,
            string ruleSet, string gxError, string model, bool isLastCycle, string kbLimitsHint)
        {
            var knowledgeBlock = BuildKnowledgeBlock(objectType);

            var lastCycleHint = isLastCycle
                ? "\nÚLTIMO INTENTO: si NO puedes corregir esta línea o función específica, NO la borres " +
                  "ni omitas la funcionalidad en silencio. Coméntala (déjala como comentario, no como código " +
                  "activo) y agrega un comentario explicando el problema real de GeneXus que impidió arreglarla. " +
                  "El resto del código que sí funciona debe quedar activo e intacto.\n\n"
                : "";

            // Corregir un error puntual reescribiendo TODO el bloque (ej. parm()) suele arrastrarse por
            // delante comentarios/formato que la respuesta original SÍ tenía bien — el modelo, enfocado
            // en el error de compilación, pierde de vista reglas de formato que quedaron lejos en el
            // contexto (correcciones largas, turnos de por medio). Reforzarlo aquí, en cada ciclo, evita
            // que se pierdan al reescribir.
            var preserveHint =
                "\nAL CORREGIR: preserva TODO lo que ya estaba bien en la respuesta original — comentarios " +
                "/* */ y // existentes, descripciones, formato de parm() (un parámetro por línea, coma al " +
                "final excepto el último, comentario /* descripción */ obligatorio en cada línea de parm()). " +
                "Corrige SOLO lo que causó el error real de GeneXus. No reescribas de cero un bloque completo " +
                "si el error es puntual — arregla esa línea/parte específica y deja el resto EXACTAMENTE igual.\n\n";

            var kbLimitsBlock = string.IsNullOrEmpty(kbLimitsHint) ? "" : kbLimitsHint + "\n\n";
            var kbMemoryBlock = BuildKbMemoryBlock(current);

            var prompt =
                "Eres el corrector de GeneXus. La siguiente respuesta JSON tiene código que NO valida " +
                "contra GeneXus. Corrígela y devuelve ÚNICAMENTE el JSON corregido {explanation, actions:[]}.\n\n" +
                "Tipo de objeto: " + (objectType ?? "(genérico)") + "\n" +
                "Reglas: " + ruleSet + "\n\n" +
                kbLimitsBlock +
                preserveHint +
                lastCycleHint +
                knowledgeBlock +
                kbMemoryBlock +
                "Error real de GeneXus:\n" + gxError + "\n\n" +
                "Respuesta a corregir:\n" + current;

            var targetObject = ExtractObjectName(ExtractActions(current));
            var targetObjects = !string.IsNullOrWhiteSpace(targetObject) ? new List<string> { targetObject } : null;

            var opts = new LlmRunOptions
            {
                SessionId     = session?.SessionId,
                AgentType     = null,
                Model         = model,
                Purpose       = "sentinel-correct",
                TargetObjects = targetObjects,
            };
            var resp = _llm.Run(opts, prompt);
            // El runner ya parsea/normaliza; reconstruimos un JSON con explanation+actions.
            return BuildResponseJson(resp);
        }

        private static string BuildResponseJson(LlmResponse resp)
        {
            if (resp == null) return "{}";
            return JsonConvert.SerializeObject(new
            {
                explanation = resp.Explanation ?? string.Empty,
                actions     = resp.Actions ?? new List<ToolCallEntry>()
            }, Formatting.None);
        }

        private static List<ToolCallEntry> ExtractActions(string llmResponse)
        {
            if (string.IsNullOrWhiteSpace(llmResponse)) return new List<ToolCallEntry>();
            try
            {
                var parsed = JsonConvert.DeserializeObject<LlmResponse>(llmResponse);
                if (parsed?.Actions != null) return parsed.Actions;
            }
            catch (Exception ex) { Log.Warn($"[ExtractActions] No era LlmResponse JSON limpio: {ex.Message}."); }
            return new List<ToolCallEntry>();
        }

        // Compara por CONTENIDO (acciones ya parseadas, no el JSON crudo — evita falsos "cambió" por
        // diferencias de formato entre la respuesta original y la reconstruida por BuildResponseJson).
        private static bool ActionsEqual(string responseA, string responseB)
        {
            var a = JsonConvert.SerializeObject(ExtractActions(responseA), Formatting.None);
            var b = JsonConvert.SerializeObject(ExtractActions(responseB), Formatting.None);
            return string.Equals(a, b, StringComparison.Ordinal);
        }

        // KbMemoryAccessor: le da al corrector el objeto en foco + relaciones de 1er nivel (acotado,
        // no la KB completa) en CADA ciclo — así una corrección no propone algo que ya choca con un
        // objeto relacionado existente. El nombre de objeto se extrae de la primera action presente
        // en la respuesta actual (todas las actions de un mismo turno son sobre el mismo objeto).
        private string BuildKbMemoryBlock(string current)
        {
            if (_kbMemory == null) return string.Empty;
            var objName = ExtractObjectName(ExtractActions(current));
            if (string.IsNullOrWhiteSpace(objName)) return string.Empty;

            string block = null;
            try { block = _kbMemory.GetFocusContext(objName); }
            catch (Exception ex) { Log.Warn("[Sentinel] BuildKbMemoryBlock('" + objName + "'): " + ex.Message); }
            return string.IsNullOrWhiteSpace(block) ? string.Empty : block + "\n\n";
        }

        private static string ExtractObjectName(List<ToolCallEntry> actions)
        {
            var first = actions?.FirstOrDefault();
            if (first?.Parameters == null) return null;
            foreach (var key in new[] { "objectName", "ObjectName" })
                if (first.Parameters.TryGetValue(key, out var v) && v != null)
                    return v.ToString();
            return null;
        }

        // Trae el RAG + skill REAL (universal + del tipo, si hay KnowledgeLoader) para que el corrector
        // no improvise. Antes el Sentinel solo tenía rule-sets de 2 líneas; este bloque le da los
        // patrones de la KB. Bug real: antes SOLO se cargaba el RAG del TIPO, nunca el UNIVERSAL — la
        // regla "GeneXus no usa 'then'" vive en el RAG universal (genexus-best-practices-rag.md), así
        // que el corrector nunca la veía durante sus propios intentos de corrección (solo la generación
        // original la tenía). Atacar la causa raíz: dársela también aquí.
        private string BuildKnowledgeBlock(string objectType)
        {
            if (_knowledge == null) return string.Empty;

            string universalRag = null, universalSkill = null, rag = null, skill = null;
            try { universalRag   = _knowledge.GetUniversalRag(); }    catch (Exception ex) { Log.Warn("[Sentinel] GetUniversalRag: " + ex.Message); }
            try { universalSkill = _knowledge.GetUniversalSkills(); } catch (Exception ex) { Log.Warn("[Sentinel] GetUniversalSkills: " + ex.Message); }
            if (!string.IsNullOrWhiteSpace(objectType))
            {
                try { rag   = _knowledge.GetTypeRag(objectType); }   catch (Exception ex) { Log.Warn("[Sentinel] GetTypeRag: " + ex.Message); }
                try { skill = _knowledge.GetTypeSkill(objectType); } catch (Exception ex) { Log.Warn("[Sentinel] GetTypeSkill: " + ex.Message); }

                if (string.IsNullOrWhiteSpace(rag))
                    Log.Warn($"[Sentinel] RAG no encontrado para tipo '{objectType}'. El corrector operará sin referencia de RAG del tipo.");
                if (string.IsNullOrWhiteSpace(skill))
                    Log.Warn($"[Sentinel] Skill no encontrado para tipo '{objectType}'. El corrector operará sin guía de skill del tipo.");
            }

            var sb = new System.Text.StringBuilder();
            if (!string.IsNullOrWhiteSpace(universalRag))
                sb.Append("Referencia (RAG universal — sintaxis base de GeneXus):\n").Append(Truncate(universalRag.Trim(), KnowledgeCharCap)).Append("\n\n");
            if (!string.IsNullOrWhiteSpace(universalSkill))
                sb.Append("Guía (skill universal):\n").Append(Truncate(universalSkill.Trim(), KnowledgeCharCap)).Append("\n\n");
            if (!string.IsNullOrWhiteSpace(rag))
                sb.Append("Referencia (RAG del tipo):\n").Append(Truncate(rag.Trim(), KnowledgeCharCap)).Append("\n\n");
            if (!string.IsNullOrWhiteSpace(skill))
                sb.Append("Guía (skill del tipo):\n").Append(Truncate(skill.Trim(), KnowledgeCharCap)).Append("\n\n");
            return sb.ToString();
        }

        // Condensa el error real + su corrección en UNA regla general (sin nombres/valores del caso
        // puntual) y la persiste por máquina — para que pedidos futuros similares no repitan el mismo
        // error. Best-effort: si falla el resumen, guarda el error crudo como respaldo (peor pero algo).
        private void TryRecordLearnedRule(SessionContext session, string objectType, string gxError, string correctedResponse, string model)
        {
            try
            {
                var prompt =
                    "En UNA sola oración corta, escribe una regla GENERAL de GeneXus (sin nombres de " +
                    "variables ni valores específicos de este caso puntual) que resuma el error real de " +
                    "GeneXus de abajo y cómo se corrige, para que sirva de guía en casos futuros similares. " +
                    "Responde ÚNICAMENTE la oración de la regla, sin explicación adicional, sin comillas, " +
                    "sin numerarla.\n\n" +
                    "Tipo de objeto: " + (objectType ?? "(genérico)") + "\n" +
                    "Error real de GeneXus:\n" + gxError + "\n\n" +
                    "Código ya corregido (referencia, para entender la corrección aplicada):\n" +
                    Truncate(correctedResponse ?? "", 1500);

                var opts = new LlmRunOptions
                {
                    // SessionId único: no ensucia el historial de la sesión opencode del chat con este
                    // prompt de resumen. CancelGroupId sí usa la sesión real, así el botón "Detener" del
                    // usuario también corta esta llamada (antes CancelRun nunca la encontraba, porque
                    // buscaba por session.SessionId y esta corría bajo una clave con GUID distinta).
                    SessionId     = (session?.SessionId ?? "sentinel") + "::learn::" + Guid.NewGuid().ToString("N").Substring(0, 8),
                    CancelGroupId = session?.SessionId,
                    AgentType     = null,
                    Model         = model,
                    Purpose       = "sentinel-learn",
                };
                var resp = _llm.Run(opts, prompt);
                var rule = (resp?.Explanation ?? "").Trim().Trim('"');

                if (!string.IsNullOrWhiteSpace(rule) && rule.Length <= 400)
                    LearnedErrorsStore.RecordRule(objectType, rule);
                else
                    LearnedErrorsStore.RecordError(objectType, gxError); // resumen vacío/raro → guardar crudo
            }
            catch (OperationCanceledException)
            {
                // Botón "Detener" durante el resumen best-effort — la corrección real YA validó bien
                // (se llega aquí solo tras result.IsValid=true), así que no hay nada que deshacer. Se
                // pierde la regla aprendida de este caso puntual, no es grave.
                Log.Info("[Sentinel] TryRecordLearnedRule cancelado por el usuario. Guardando error crudo como respaldo.");
                LearnedErrorsStore.RecordError(objectType, gxError);
            }
            catch (Exception ex)
            {
                Log.Warn("[Sentinel] TryRecordLearnedRule falló, guardando error crudo como respaldo: " + ex.Message);
                LearnedErrorsStore.RecordError(objectType, gxError);
            }
        }

        private static string RuleSetFor(string objectType)
        {
            if (!string.IsNullOrEmpty(objectType) && RuleSets.TryGetValue(objectType, out var rs))
                return rs;
            return "Genérico: sigue las definiciones reales de la KB, no ejemplos. Código GeneXus válido.";
        }

        private static void LogObservability(string objectType, int cycles, bool success, string gxError, string ruleSet)
        {
            // Agregable por tipo: si un tipo muestra alta tasa de fallo/muchos ciclos → señal para experto dedicado.
            Log.Info($"[Sentinel:OBS] {{ objectType={objectType ?? "?"}, cyclesUsed={cycles}, success={success}, " +
                     $"gxError={(string.IsNullOrEmpty(gxError) ? "-" : Truncate(gxError, 200))}, ruleSet={(objectType ?? "generic")} }}");
        }

        private static string Truncate(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? s : s.Substring(0, max) + "…";
    }
}
