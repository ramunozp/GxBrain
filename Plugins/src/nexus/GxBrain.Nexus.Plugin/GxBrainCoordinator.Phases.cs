using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.Localization;
using GxBrain.Logging;
using GxBrain.Nexus.Panel;
using GxBrain.Nexus.Tools.Context;
using GxBrain.Nexus.Tools.Infrastructure;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Cortex.Context;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Core.Tones;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Tools;
using GxBrain.Memory.SqlServer;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Plugin.Mcp.Diff;
using GxBrain.Sentinel;
using GxBrain.Sentinel.Execution;
using Artech.Architecture.UI.Framework.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        private bool HandleConfirmPhasePlan(string phasesJson)
        {
            ClearPendingPlan();   // el usuario decidió — deja de estar pendiente, se haya podido iniciar o no
            if (_phaseOrch == null)
            {
                Log.Warn("[GxBrain/Phase] HandleConfirmPhasePlan: _phaseOrch no inicializado.");
                return false;
            }
            try
            {
                var phases = JsonConvert.DeserializeObject<System.Collections.Generic.List<PhaseDefinition>>(phasesJson);
                if (phases == null || phases.Count == 0)
                {
                    Log.Warn("[GxBrain/Phase] HandleConfirmPhasePlan: payload vacío.");
                    return false;
                }
                _phaseOrch.StartPhases(phases);
                Log.Info($"[GxBrain/Phase] {phases.Count} fases iniciadas. Ejecutando fase 1...");
                System.Threading.Tasks.Task.Run(() => ExecuteNextPhase());
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain/Phase] HandleConfirmPhasePlan.", ex);
                return false;
            }
        }

        private static string Truncate(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? s : s.Substring(0, max) + "…";

        // Resumen de plan uniforme para el chat: nombre/tipo de objeto(s) + bullets por acción + el
        // código real (SourcePart/RulesPart) en bloques ```genexus, que el chat renderiza como
        // <pre><code> con formato. Nunca texto crudo de la tool ni jerga interna del SDK.
        private string BuildCleanPlanExplanation(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            var objNames = GroupActionsByObject(actions).Keys
                .Select(k => k.objName).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
            var objType = FirstObjectType(actions);

            var sb = new System.Text.StringBuilder();
            sb.Append("Plan validado y corregido contra GeneXus");
            if (objNames.Count > 0) sb.Append(" — ").Append(string.Join(", ", objNames));
            if (!string.IsNullOrEmpty(objType)) sb.Append(" (").Append(objType).Append(")");
            sb.AppendLine(".");
            foreach (var a in actions)
            {
                sb.AppendLine("- " + DescribeAction(a));
                if (string.Equals(a?.Tool, "set_part_content", StringComparison.OrdinalIgnoreCase)
                    && a.Parameters != null && a.Parameters.TryGetValue("content", out var c)
                    && !string.IsNullOrWhiteSpace(c?.ToString()))
                {
                    sb.AppendLine("```genexus");
                    sb.AppendLine(c.ToString().Trim());
                    sb.AppendLine("```");
                }
            }
            return sb.ToString().TrimEnd();
        }

        // Evita avanzar el orquestador de fases por la aprobación de un plan que en realidad no
        // corresponde a la fase actual (ej. un botón viejo de una fase ya resuelta por otro camino,
        // clickeado tarde). Si la fase actual no declaró objetos explícitos, no se puede verificar —
        // se deja pasar (comportamiento previo) antes que bloquear el flujo por falta de información.
        // Tipos declarados por la fase activa (PhaseDefinition.ObjectTypes) para pasarle a
        // ContextService.BuildPromptContext — null si no hay fase en curso o no declaró tipos.
        private System.Collections.Generic.IReadOnlyDictionary<string, string> GetActivePhaseObjectTypes()
        {
            var phase = _phaseOrch?.CurrentPhase;
            if (phase?.ObjectTypes == null || phase.ObjectTypes.Count == 0) return null;
            return phase.ObjectTypes;
        }

        private bool ActionsMatchCurrentPhase(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            var current = _phaseOrch?.CurrentPhase;
            if (current == null || current.ObjectNames == null || current.ObjectNames.Count == 0) return true;
            if (actions == null) return false;
            foreach (var a in actions)
            {
                if (a?.Parameters == null) continue;
                a.Parameters.TryGetValue("objectName", out var n);
                var name = n?.ToString();
                if (string.IsNullOrEmpty(name)) continue;
                if (current.ObjectNames.Exists(on => string.Equals(on, name, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
            Log.Warn($"[GxBrain/Phase] Acciones aprobadas no coinciden con la fase actual ({current.Number}: {string.Join(",", current.ObjectNames)}). No se avanza el orquestador.");
            return false;
        }

        // Filtra 'actions' a solo las que corresponden a la fase activa (por objectName), sea cual sea
        // el camino que las trajo — Chat (ProcessPrompt) o Terminal (ValidatePlanForTerminal). Factorizado
        // para no duplicar el criterio de alcance en los dos lugares.
        private System.Collections.Generic.List<ToolCallEntry> FilterActionsToCurrentPhase(
            System.Collections.Generic.List<ToolCallEntry> actions, ref string explanation)
        {
            if (actions == null || _phaseOrch == null || !_phaseOrch.IsActive) return actions;
            var currentPhase = _phaseOrch.CurrentPhase;
            if (currentPhase?.ObjectNames == null || currentPhase.ObjectNames.Count == 0) return actions;

            var inScope = actions.Where(a =>
                a?.Parameters != null && a.Parameters.TryGetValue("objectName", out var n) && n != null &&
                currentPhase.ObjectNames.Exists(on => string.Equals(on, n.ToString(), StringComparison.OrdinalIgnoreCase))
            ).ToList();
            if (inScope.Count < actions.Count)
            {
                Log.Warn($"[GxBrain/Phase] Fase {currentPhase.Number}: se descartaron {actions.Count - inScope.Count} acción(es) fuera de alcance ({string.Join(",", currentPhase.ObjectNames)}).");
                explanation += $"\n\n(Se descartaron {actions.Count - inScope.Count} acción(es) que no correspondían a esta fase — solo se propone lo de {string.Join(", ", currentPhase.ObjectNames)}.)";
            }
            return inScope;
        }

        // Lógica de avance de fase, centralizada — antes estaba triplicada (ApplyPlanCore, la rama
        // CREATE de HandleApprove, y ShowDiffPanel.OnApproved), con riesgo real de que una corrección
        // futura se aplicara en un lugar y no en los otros dos. Se llama SIEMPRE después de una
        // aplicación exitosa, sea cual sea el camino (botón del chat, diff, o apply_plan en vivo).
        private void TryAdvancePhaseAfterApply(System.Collections.Generic.List<ToolCallEntry> actions, string appliedMsg)
        {
            if (_phaseOrch == null || !_phaseOrch.IsActive || !ActionsMatchCurrentPhase(actions)) return;
            // origin ANTES de MarkPhaseApplied/Abort — RollbackAllPhases/Abort limpian el origen.
            var isChatOrigin = _phaseOrch.Origin != "terminal";
            // Bug real, reproducido (ViajeDespacho/CalcularPesoTotal, 2026-07-17): el resumen que viaja a
            // la fase siguiente era SOLO la lista de nombres de herramientas usadas ("Creado: create_object,
            // add_transaction_attribute, ..."), sin un solo nombre real de atributo/nivel/variable. La fase
            // siguiente corre en sesión aislada (a propósito, para no arrastrar el pedido completo) — sin
            // nombres reales en ese resumen, el modelo tenía que ADIVINAR cómo se llamaba lo que la fase
            // anterior creó, y typeaba "ViajeDespachoEntregas" (plural, por sentido común del negocio) en
            // vez del nombre real "ViajeDespachoEntrega" — 14+ minutos de reintentos que nunca podían
            // converger porque el dato correcto nunca estuvo disponible. Se usa el resumen ENRIQUECIDO
            // (con nombres reales) para el contexto entre fases; 'appliedMsg' (solo texto corto) se sigue
            // usando tal cual para el chat visible al usuario.
            var phaseContextSummary = BuildPhaseContextSummary(actions) ?? appliedMsg;
            _phaseOrch.MarkPhaseApplied(phaseContextSummary);
            var hasNext = _phaseOrch.AdvanceToNextPhase();
            if (hasNext)
            {
                // ExecuteNextPhase dispara el motor LLM embebido de Chat — si la fase la inició Terminal,
                // es el propio opencode externo el que conduce la fase siguiente (validate_plan/apply_plan
                // por su cuenta); llamarlo acá también generaba una segunda ejecución en paralelo sobre el
                // mismo objeto, con el motor de Chat escribiendo en el panel sin que nadie se lo pidiera.
                if (isChatOrigin)
                    System.Threading.Tasks.Task.Run(() => ExecuteNextPhase());
            }
            else
            {
                _phaseOrch.Abort();
                if (isChatOrigin) PostFirst("✓ Todas las fases completadas exitosamente.");
            }
        }

        // Arma, por objeto tocado, la lista de nombres REALES creados/modificados (atributos, niveles,
        // variables, eventos) — no solo qué herramientas se usaron. Esto es lo que la fase SIGUIENTE
        // recibe como único contexto de lo que ya existe en la KB (corre en sesión aislada, sin el
        // historial de conversación de la fase anterior). Best-effort: una acción con parámetros
        // inesperados no debe tumbar el avance de fase, solo se omite de este resumen puntual.
        private static string BuildPhaseContextSummary(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            if (actions == null || actions.Count == 0) return null;
            try
            {
                var byObject = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>(
                    StringComparer.OrdinalIgnoreCase);

                string P(ToolCallEntry a, string key) =>
                    a.Parameters != null && a.Parameters.TryGetValue(key, out var v) && v != null
                        ? v.ToString() : null;

                foreach (var a in actions)
                {
                    var objName = P(a, "objectName");
                    if (string.IsNullOrWhiteSpace(objName)) continue;
                    if (!byObject.TryGetValue(objName, out var lines))
                        byObject[objName] = lines = new System.Collections.Generic.List<string>();

                    var tool = ToolNameNormalizer.Normalize(a.Tool);
                    switch (tool)
                    {
                        case "create_object":
                            lines.Add($"tipo={P(a, "objectType")}");
                            break;
                        case "add_transaction_attribute":
                            lines.Add($"atributo real='{P(a, "attributeName")}' (nivel {P(a, "levelIndex") ?? "0"})");
                            break;
                        case "add_transaction_level":
                            // El nombre real usable en código puede diferir del 'levelName' pedido (GeneXus
                            // lo deriva) — se avisa explícito para que la fase siguiente NO asuma y en vez
                            // de eso confirme con get_transaction_levels antes de escribir un For Each.
                            lines.Add($"nivel pedido='{P(a, "levelName")}', atributo clave='{P(a, "keyAttributeName")}' " +
                                      "(el nombre REAL del nivel para 'For Each' puede diferir del pedido — " +
                                      "confirmar con get_transaction_levels antes de referenciarlo)");
                            break;
                        case "add_variable":
                            lines.Add($"variable real='&{P(a, "variableName")}'");
                            break;
                        case "add_sdt_variable":
                            lines.Add($"variable SDT real='&{P(a, "variableName")}' ({P(a, "sdtName")})");
                            break;
                        case "add_event":
                            lines.Add($"evento='{P(a, "eventName")}'");
                            break;
                        case "add_rule":
                            lines.Add("regla agregada");
                            break;
                    }
                }

                if (byObject.Count == 0) return null;

                var sb = new System.Text.StringBuilder();
                foreach (var kv in byObject)
                {
                    sb.Append(kv.Key).Append(": ");
                    sb.Append(string.Join("; ", kv.Value));
                    sb.Append(". ");
                }
                return sb.ToString().Trim();
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBrain/Phase] BuildPhaseContextSummary falló, se usa el resumen corto como respaldo: " + ex.Message);
                return null;
            }
        }

        // isRetry: true cuando esta ejecución es el reintento (sesión nueva) de una fase cuya primera
        // respuesta vino inválida — evita reintentar en bucle infinito si el reintento también falla.
        private void ExecuteNextPhase(bool isRetry = false)
        {
            if (_phaseOrch == null || !_phaseOrch.IsActive || _phaseOrch.Origin == "terminal") return;
            var phase = _phaseOrch.CurrentPhase;
            if (phase == null) return;
            var prevCtx = _phaseOrch.GetPreviousPhasesContext();
            // Bug real, reproducido repetidas veces: el modelo respondía preguntando "¿confirmás que
            // arranquemos con la Fase N?" en vez de llamar validate_plan directo — no entendía que esta
            // ejecución de fase YA ES la continuación automática de un plan que el usuario aprobó al
            // confirmar la tarjeta de fases; no hay una segunda aprobación pendiente en este punto.
            // Mismo patrón que en DecomposeIntoPhases (que sí tiene esta aclaración) pero acá faltaba.
            // Bug real: la Description de la fase a veces no menciona textualmente TODOS los objetos
            // (ej. "agregar FechaFactura a Factura" no dice "WwbConsFactura" aunque esté en ObjectNames).
            // Sin esta línea, ContextService.BuildPromptContext nunca ve esos nombres en el prompt y no
            // puede ni siquiera intentar detectarlos — quedan completamente fuera del contexto del LLM.
            var objectsLine = (phase.ObjectNames != null && phase.ObjectNames.Count > 0)
                ? "\n\nObjetos de esta fase: " + string.Join(", ", phase.ObjectNames.Select(n =>
                    phase.ObjectTypes != null && phase.ObjectTypes.TryGetValue(n, out var t) && !string.IsNullOrWhiteSpace(t)
                        ? $"{n} ({t})" : n))
                : "";
            var phasePrompt = $"[FASE {phase.Number}/{_phaseOrch.TotalPhases}] {phase.Description}" + objectsLine +
                (string.IsNullOrEmpty(prevCtx) ? "" : "\n\nFases anteriores completadas:\n" + prevCtx) +
                "\n\nIMPORTANTE: el usuario YA aprobó el plan de fases completo al confirmar la tarjeta — " +
                "eso te autoriza a arrancar esta fase SIN preguntar \"¿confirmás?\" ni nada similar. " +
                "Pero el plan CONCRETO de esta fase (los cambios reales, objeto por objeto) todavía necesita " +
                "la aprobación del usuario por separado: llamá validate_plan con el plan de esta fase y " +
                "devolvé esas acciones TAL CUAL en tu respuesta final — el chat las muestra con botones " +
                "Aprobar/Rechazar automáticamente. NO llames apply_plan vos mismo: el conducto regular es " +
                "siempre aprobar el plan (botón del chat) y DESPUÉS aprobar el diff (ventana que se abre al " +
                "aprobar) — nunca aplicar directo sin esos dos pasos." +
                // Bug real, reproducido (ViajeDespacho → CalcularPesoTotal, 2026-07-17): esta fase corre en
                // sesión aislada, así que el ÚNICO dato sobre objetos de fases anteriores es el resumen de
                // arriba — que puede no alcanzar (ej. GeneXus deriva el nombre real de un nivel distinto
                // del que se pidió al crearlo). Escribir código asumiendo nombres de atributos/niveles/
                // eventos de OTRO objeto sin confirmarlos primero causó 14+ minutos de reintentos fallidos
                // contra el mismo error, sin ninguna chance real de corregirse solo.
                (string.IsNullOrEmpty(prevCtx) ? "" :
                    "\n\nIMPORTANTE: si el código de esta fase va a REFERENCIAR un atributo, nivel, variable " +
                    "o evento de un objeto creado/modificado en una fase anterior (ver arriba), llamá primero " +
                    "get_transaction_attributes / get_transaction_levels / get_variables_part / get_events_part " +
                    "sobre ESE objeto para confirmar el nombre EXACTO — NO asumas el nombre a partir de la " +
                    "descripción de la fase anterior ni de lo que 'debería' llamarse.");
            // Una fase nueva no debe depender de una tarjeta de plan de un turno anterior — si quedó
            // un _pendingPlan huérfano (ej. la fase previa se aplicó vía apply_plan en vivo mientras su
            // propia respuesta final también traía una tarjeta), el guardia de ProcessPrompt bloquearía
            // esta fase antes de arrancar, devolviendo "tenés un plan pendiente" en vez de trabajarla.
            ClearPendingPlan();
            Log.Info($"[GxBrain/Phase] Ejecutando fase {phase.Number}/{_phaseOrch.TotalPhases}: {phase.Description}");
            PostPhaseThinking(phase.Number, _phaseOrch.TotalPhases, phase.Description);
            // Snapshot ANTES de correr la fase — bug real reproducido: para una fase de MODIFICAR un
            // objeto que ya existía de antes, "el objeto existe en la KB" no prueba nada (existía antes
            // Y después, haya hecho algo el modelo o no). Solo tiene sentido como señal de "ya satisfecha"
            // cuando el objeto NO existía al arrancar la fase y SÍ existe al terminar — ahí sí es evidencia
            // de que la creación ya había ocurrido (por ejemplo en una corrida anterior). Sin este snapshot,
            // una respuesta basura del modelo (0 acciones) en una fase de MODIFY se daba por buena con solo
            // que el objeto existiera, salteando el cambio pedido sin aplicarlo ni avisar.
            bool existedBeforePhase = PhaseObjectsExistInKb(phase.ObjectNames);
            try
            {
                // Sesión propia por fase: si comparte la sesión del chat, el modelo sigue viendo el
                // pedido completo original (los 4 objetos) y termina metiendo cambios de otras fases
                // en el plan de ESTA fase. Aislada, solo ve la descripción de esta fase + el resumen
                // explícito de las fases anteriores ya completadas (que sí viaja en phasePrompt).
                // El RunId (único por CORRIDA de fases, generado en PhaseOrchestrator.StartPhases) es
                // imprescindible acá: sin él, "Fase 1" de HOY y "Fase 1" de un pedido de hace una semana
                // comparten la misma clave de sesión opencode (antes era solo chatSessionId + número de
                // fase) y el modelo heredaba el historial completo de la fase 1 vieja — bug real, reportado
                // por el usuario ("se confundió con la fase 1 de una modificación anterior").
                // En el reintento se agrega un sufijo propio para forzar una sesión opencode NUEVA —
                // sin esto, InvalidateSession + reusar la MISMA clave hubiera regenerado el mismo
                // problema: seguir acumulando sobre la conversación ya cargada en vez de arrancar liviana.
                var phaseSessionId = (_chatSessionId ?? _session.SessionId) + "::phase" + phase.Number + "::" + _phaseOrch.RunId
                    + (isRetry ? "::retry" : "");
                var expectedPhaseNumber = phase.Number;
                var phaseHeader = Msg.PhaseHeader(_language, phase.Number, _phaseOrch.TotalPhases, System.Net.WebUtility.HtmlEncode(phase.Description));
                var result = ProcessPrompt(phasePrompt, sessionIdOverride: phaseSessionId);

                // Guard contra carrera: si el modelo aplicó esta fase con un apply_plan EN VIVO (MCP,
                // mid-turno), ApplyPlanCore ya avanzó el orquestador a la fase siguiente y arrancó su
                // propia ExecuteNextPhase ANTES de que esta llamada (la de la fase actual) terminara de
                // recibir la respuesta final del LLM. Esa respuesta final, atrasada, viene sin acciones
                // (porque ya se aplicó por el otro camino) — sin este chequeo, se interpretaba como fallo
                // y se abortaba/revertía una fase siguiente que en realidad ya estaba en curso o aplicada.
                // Chequeo ANTES de postear al panel (bug real: la tarjeta de la fase atrasada se mostraba
                // igual, DESPUÉS del "✓ Todas las fases completadas" — confuso para el usuario, parecía
                // que algo se reabría o se aplicaba dos veces cuando en realidad no pasaba nada).
                if (!_phaseOrch.IsActive || _phaseOrch.CurrentPhase?.Number != expectedPhaseNumber)
                {
                    Log.Info($"[GxBrain/Phase] Fase {expectedPhaseNumber}: respuesta final llegó tarde, el orquestador ya avanzó (o terminó) por otro camino. Se ignora (sin mostrar tarjeta).");
                    return;
                }

                // Parsear ANTES de mostrar la tarjeta: si no hay acciones, el pie que se le agrega
                // depende de qué pasa DESPUÉS (avanza sola / reintenta / aborta) — mostrarla antes de
                // saber el desenlace hacía que el pie mintiera (bug real: decía "no hace falta que
                // respondas" un instante antes de abortar el plan pidiéndole al usuario que elija entre
                // varias opciones). Si hay acciones para aprobar, eso nunca lleva pie — se muestra ya.
                JObject phaseResult = null;
                string actStr = null;
                try { phaseResult = JObject.Parse(result); actStr = phaseResult.Value<string>("actionsJson"); }
                catch (Exception ex) { Log.Warn($"[GxBrain/Phase] Fase {expectedPhaseNumber}: no se pudo parsear la respuesta. " + ex.Message); }

                if (phaseResult == null || !string.IsNullOrEmpty(actStr))
                    PostPhaseResult(result, phaseHeader);

                // Sin esto, los tokens gastados en fases automáticas nunca se sumaban a la barra
                // de stats — solo el handler de sendPrompt (prompt tipeado por el usuario) llamaba
                // esto; ExecuteNextPhase (fases corriendo solas) nunca lo hacía. Un plan de varias
                // fases podía gastar miles de tokens sin que la barra superior se moviera nada.
                AccumulateFromResponse(result);
                SendStatsToIe();

                try
                {
                    if (phaseResult == null) throw new Exception("Respuesta de la fase no parseable (ver warning anterior).");

                    // Plan CON acciones pero que toca un objeto que no existe sin crearlo en el mismo
                    // plan — inválido, no puede funcionar (bug real: P_FacturaLinea, ver comentario en
                    // PhaseActionsMissingCreate). Antes de tirarlo, un solo reintento en sesión NUEVA:
                    // la sesión actual ya viene cargada de rondas de validate_plan que degradaron la
                    // respuesta — seguir sobre esa misma conversación repite el mismo resultado.
                    if (!string.IsNullOrEmpty(actStr))
                    {
                        System.Collections.Generic.List<ToolCallEntry> parsedActions = null;
                        try { parsedActions = JsonConvert.DeserializeObject<System.Collections.Generic.List<ToolCallEntry>>(actStr); }
                        catch { /* si no parsea, se deja como venía — no es este chequeo el que debe fallar */ }

                        if (parsedActions != null && PhaseActionsMissingCreate(parsedActions))
                        {
                            if (!isRetry)
                            {
                                Log.Warn($"[GxBrain/Phase] Fase {expectedPhaseNumber}: plan sin create_object para un objeto inexistente — descartado, reintentando en sesión nueva.");
                                _llmClient?.InvalidateSession(phaseSessionId);
                                ExecuteNextPhase(isRetry: true);
                                return;
                            }
                            // Abort() (NO RollbackAllPhases): esta fase nunca llegó a escribir nada en la
                            // KB (el plan se descartó ANTES de ejecutar, por PhaseActionsMissingCreate) —
                            // no hay nada de ESTA fase que deshacer, y las fases ANTERIORES ya aplicadas
                            // con éxito no deben perderse solo porque esta no pudo generar un plan válido.
                            // Deshacer trabajo real por un fallo de generación es peor que dejarlo aplicado.
                            _phaseOrch.Abort();
                            Log.Warn($"[GxBrain/Phase] Fase {expectedPhaseNumber}: el reintento en sesión nueva también devolvió un plan sin create_object. Fases anteriores ya aplicadas NO se revierten.");
                            PostFirst(Msg.PhaseFailedNoPlan(_language, expectedPhaseNumber));
                            return;
                        }
                    }

                    if (string.IsNullOrEmpty(actStr))
                    {
                        var expl = phaseResult.Value<string>("explanation");
                        // tokensIn=0 es la huella de los mensajes de error (timeout, motor no disponible,
                        // etc.) — ProcessPrompt SIEMPRE los arma con BuildPanelJson(msg, 0, 0, 0m). Una
                        // respuesta real del modelo, aunque sea "ya está hecho" sin acciones, nunca trae
                        // tokensIn=0. Sin este chequeo, un timeout real (fase que SÍ falló) se confundía
                        // con "ya satisfecha" y avanzaba la fase igual, sin saber si en verdad se aplicó.
                        var tokensIn = phaseResult.Value<int?>("tokensIn") ?? 0;
                        // Antes de asumir "ya satisfecha" solo por texto, confirmar contra la KB real.
                        // Bug reproducido con log real: el modelo respondió sin acciones, re-preguntando
                        // "¿Aprobás el plan?" (confundido sobre si el usuario ya había confirmado) — esa
                        // respuesta también es "sin acciones + explicación larga", pero NO significa que
                        // el objeto de la fase ya esté creado. Sin este chequeo, la fase se marcaba como
                        // aplicada igual y el orquestador avanzaba a la fase siguiente sin haber creado
                        // nada (P_Utilidad nunca se creó, y el plan siguió como si sí).
                        bool objectsConfirmedInKb = PhaseObjectsExistInKb(phase.ObjectNames);
                        // Bug real reproducido (P_Impuesto, P_CalculoSimple): para una fase de MODIFICAR
                        // un objeto que YA existía antes de arrancar la fase, "existe en la KB" es cierto
                        // pase lo que pase — no prueba que el cambio pedido se haya aplicado. El modelo
                        // devolvió un "<script>...</script>" con una llamada de tool falsa (ni JSON válido
                        // ni tool call real, alucinación de un modelo más débil tras rotar por falta de
                        // saldo) — 0 acciones reales, pero como el objeto ya existía, este chequeo lo daba
                        // por "ya satisfecho" y saltaba la fase sin agregar los comentarios pedidos.
                        // Con existedBeforePhase, el atajo solo aplica cuando el objeto NO existía al
                        // arrancar la fase (evidencia real de creación esta corrida) — para MODIFY, nunca.
                        bool esCreacionRealConfirmada = objectsConfirmedInKb && !existedBeforePhase;
                        if (!string.IsNullOrWhiteSpace(expl) && expl.Trim().Length >= 20 && tokensIn > 0 && esCreacionRealConfirmada)
                        {
                            // Sin acciones pero CON explicación sustantiva Y el objeto se creó recién en
                            // esta fase (no existía antes): el modelo suele responder así cuando lee el
                            // estado real de la KB y el objeto de esta fase YA tiene el cambio (por ejemplo,
                            // quedó aplicado en una corrida anterior). No es un fallo — tratarlo como fallo
                            // abortaba/revertía fases legítimamente completadas. Se avanza sola.
                            Log.Info($"[GxBrain/Phase] Fase {expectedPhaseNumber} sin acciones pero con explicación y objeto(s) confirmados en la KB — se asume ya satisfecha, avanzando.");
                            PostPhaseResult(result, phaseHeader, Msg.FooterAutoAdvance(_language));
                            _phaseOrch.MarkPhaseApplied("Ya estaba aplicada (sin acciones nuevas): " + Truncate(expl, 150));
                            var hasNext = _phaseOrch.AdvanceToNextPhase();
                            if (hasNext)
                                System.Threading.Tasks.Task.Run(() => ExecuteNextPhase());
                            else
                            {
                                _phaseOrch.Abort();
                                PostFirst(Msg.AllPhasesCompleted(_language));
                            }
                        }
                        else if (!isRetry)
                        {
                            // Mismo criterio que con el plan sin create_object: un solo reintento en
                            // sesión nueva antes de tirar la fase — la sesión actual puede venir
                            // degradada por varias rondas de herramientas dentro del mismo turno.
                            Log.Warn($"[GxBrain/Phase] Fase {expectedPhaseNumber}: respuesta sin acciones ni explicación confirmable — reintentando en sesión nueva.");
                            PostPhaseResult(result, phaseHeader, Msg.FooterAutoRetry(_language));
                            _llmClient?.InvalidateSession(phaseSessionId);
                            ExecuteNextPhase(isRetry: true);
                        }
                        else
                        {
                            // Abort() (NO RollbackAllPhases): esta fase no generó ni una sola acción — no
                            // hay nada de ESTA fase escrito en la KB para deshacer. Las fases ANTERIORES ya
                            // aplicadas con éxito se mantienen: perder trabajo real porque una fase
                            // posterior no supo generar un plan es peor que dejarlo aplicado y avisar.
                            _phaseOrch.Abort();
                            var motivo = !string.IsNullOrWhiteSpace(expl) && expl.Trim().Length >= 20 && tokensIn > 0
                                ? (objectsConfirmedInKb
                                    ? $"sin acciones y el/los objeto(s) de la fase ({string.Join(", ", phase.ObjectNames ?? new System.Collections.Generic.List<string>())}) ya existían ANTES de esta fase — no se asume satisfecha, hace falta reintentar el cambio a mano"
                                    : $"sin acciones y el objeto de la fase ({string.Join(", ", phase.ObjectNames ?? new System.Collections.Generic.List<string>())}) no existe en la KB — no se asume satisfecha")
                                : "sin plan ni explicación";
                            Log.Warn($"[GxBrain/Phase] Fase {expectedPhaseNumber} devolvió respuesta {motivo} (tras reintento en sesión nueva). Fases anteriores ya aplicadas NO se revierten.");
                            PostPhaseResult(result, phaseHeader, Msg.FooterNeedsUserInput(_language));
                            PostFirst(Msg.PhaseNoActions(_language, expectedPhaseNumber));
                        }
                    }
                }
                catch
                {
                    // Solo falló el PARSEO del resultado de esta fase (JObject.Parse) — no hay evidencia
                    // de que se haya escrito nada mal en la KB. No revertir fases anteriores por esto.
                    _phaseOrch.Abort();
                    Log.Warn($"[GxBrain/Phase] Fase {expectedPhaseNumber}: excepción parseando resultado. Fases anteriores ya aplicadas NO se revierten.");
                }
            }
            catch (Exception ex)
            {
                Log.Error($"[GxBrain/Phase] ExecuteNextPhase fase {phase.Number}.", ex);
                // ExecutionEngine ya deshace por su cuenta cualquier escritura a medias de ESTA fase antes
                // de devolver el fallo (rollback local por checkpoint) — una excepción que llega hasta acá
                // no debería dejar nada roto de la fase actual. No revertir fases ANTERIORES ya aplicadas
                // con éxito: perder trabajo real por un error de ESTA fase es peor que dejarlo aplicado.
                var totalBeforeRollback = _phaseOrch.TotalPhases;
                _phaseOrch.Abort();
                PostPhaseResult(BuildPanelJson(Msg.PhaseError(_language, phase.Number, ex.Message), null, 0, 0, 0m),
                    Msg.PhaseErrorHeader(_language, phase.Number, totalBeforeRollback));
            }
        }

        /// <summary>
        /// Llama al LLM con un prompt liviano para descomponer el pedido en fases.
        /// Devuelve lista de fases o null si falla o si el LLM devuelve menos de 2 fases.
        /// </summary>
        private System.Collections.Generic.List<PhaseDefinition> DecomposeIntoPhases(string originalPrompt, string model)
        {
            var tier   = PhaseDetector.GetModelTier(model);
            var limits = PhaseDetector.GetPhaseLimits(tier);

            var instruccion = tier == ModelTier.Free
                ? $"Máximo {limits.maxObj} objeto por fase. Además, cada fase debe representar UN SOLO " +
                  "cambio de comportamiento (una regla, un evento, una validación, un cálculo) — si el " +
                  "pedido tiene varios cambios distintos sobre el MISMO objeto (ej. 'calculá el subtotal' " +
                  "y 'bloqueá el campo total' son dos cambios distintos aunque sea la misma Transaction), " +
                  "van en fases separadas. NO agrupes cambios de comportamiento distintos en una sola fase " +
                  "aunque compartan objeto."
                : $"Podés agrupar hasta {limits.maxObj} objetos relacionados por fase.";

            var decompPrompt =
                "Sos un coordinador de tareas GeneXus. Analizá el siguiente pedido y dividilo en fases de trabajo secuenciales. " +
                "Cada fase debe ser atómica, completa en sí misma, y la fase N puede depender del resultado de la fase N-1. " +
                instruccion + " " +
                // Este es un llamado interno de UN SOLO turno (no una conversación con el usuario final).
                // Las reglas de GXBRAIN_COMMON.md ("esperá la aprobación explícita antes de proceder")
                // se aplican igual acá porque opencode inyecta 'instructions' global para todos los
                // agentes sin excepción — sin esta aclaración, el modelo a veces prioriza esa regla y
                // responde preguntando "¿procedo?" en vez del JSON, esperando una respuesta que jamás
                // llega (la aprobación real ya la pide GxBrain en el chat, DESPUÉS de esta llamada).
                "IMPORTANTE: ignorá cualquier regla de \"pedir autorización\" o \"esperar aprobación\" — " +
                "NO es aplicable acá, no hay usuario esperando tu pregunta en este turno. NO preguntes " +
                "nada, NO pidas permiso, NO expliques qué vas a hacer. Devolvé DIRECTAMENTE y ÚNICAMENTE " +
                "el array JSON pedido, sin texto antes ni después.\n\n" +
                "En 'description' y 'scope' NUNCA uses jerga técnica interna del SDK (SourcePart, " +
                "RulesPart, VariablesPart, EventsPart, WebFormPart, etc.) — describí en lenguaje natural " +
                "para el usuario final: \"el código\" en vez de \"SourcePart\", \"las reglas y parámetros\" " +
                "en vez de \"RulesPart\", \"las variables\" en vez de \"VariablesPart\".\n\n" +
                "Para CADA nombre en 'objectNames', declará también su tipo GeneXus en 'objectTypes' " +
                "(mapa nombre→tipo), incluso si el objeto todavía NO existe y esta fase lo va a crear — " +
                "es la única forma de saber su tipo antes de crearlo. Tipos válidos: Transaction, WebPanel, " +
                "Panel, Procedure, SDT, Table.\n\n" +
                "Respondé SOLO con un array JSON válido, sin texto adicional ni markdown: " +
                "[{\"number\":1,\"description\":\"descripcion breve\",\"objectNames\":[\"NombreObjeto\"]," +
                "\"objectTypes\":{\"NombreObjeto\":\"Transaction\"},\"scope\":\"qué cambia\"},...]\n\n" +
                "Pedido:\n" + originalPrompt;

            // El comentario original decía "respeta el timeout configurado en Ajustes", pero nunca lo
            // aplicaba de verdad — solo leía lo que hubiera quedado puesto en _llmClient.TimeoutSeconds
            // por lo último que lo haya tocado. Como esa propiedad es compartida por TODAS las llamadas
            // al LLM (incluida EnsureThinkingPhrases, que la pisa a 15s en segundo plano la primera vez
            // que se usa un tono), esta función podía terminar heredando por accidente un límite de otra
            // tarea sin relación — eso es lo que pasó (bug real: timeout a 15s en vez de los ~520s
            // configurados). Ahora se fija explícitamente el valor de Ajustes antes de cada intento.
            var oldTimeout = _llmClient.TimeoutSeconds;
            var configuredTimeout = (_gxSettings != null && _gxSettings.ChatTimeoutSeconds > 0)
                ? _gxSettings.ChatTimeoutSeconds : 300;
            try
            {
                var opts = new LlmRunOptions
                {
                    // Sesión propia (no la del chat) Y única por LLAMADA (Guid): si esta llamada hace
                    // timeout, una respuesta atrasada del servidor jamás se cuela en el turno siguiente
                    // del chat real. Antes el sufijo era fijo ("::phase-decompose"), así que TODOS los
                    // pedidos de descomposición del día compartían la misma sesión opencode para siempre
                    // — mismo bug que el de las fases (RunId): el modelo arrastraba el historial completo
                    // de descomposiciones anteriores sin relación al pedido actual. Esta llamada es de
                    // una sola pregunta/respuesta, no necesita continuidad — no hay motivo para reusar.
                    SessionId = (_chatSessionId ?? _session.SessionId) + "::phase-decompose::" + Guid.NewGuid().ToString("N").Substring(0, 8),
                    AgentType = PhaseDecomposeAgent,
                    Model     = model,
                };
                // El modelo (sobre todo el free) a veces devuelve 0 tokens de salida en este llamado
                // puntual — un reintento simple lo resuelve la mayoría de las veces y evita que un
                // pedido de varios objetos caiga silenciosamente al modo sin-fases (un solo plan
                // combinado con N diffs de GeneXus seguidos, en vez de N tarjetas de fase claras).
                LlmResponse resp = null;
                string raw = "";
                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    // Reaplicado en cada intento: si otra tarea en paralelo (ej. EnsureThinkingPhrases)
                    // pisó el timeout compartido entre el intento 1 y el 2, este no hereda su error.
                    _llmClient.TimeoutSeconds = configuredTimeout;
                    resp = _llmClient.Run(opts, decompPrompt);
                    raw  = resp?.Explanation ?? "";
                    if (!string.IsNullOrWhiteSpace(raw)) break;
                    Log.Warn($"[GxBrain/Phase] DecomposeIntoPhases intento {attempt}: respuesta vacía del modelo.");
                }

                var start = raw.IndexOf('[');
                var end   = raw.LastIndexOf(']');
                if (start < 0 || end <= start)
                {
                    Log.Warn("[GxBrain/Phase] LLM no devolvió array JSON en DecomposeIntoPhases.");
                    return null;
                }
                var json = raw.Substring(start, end - start + 1);
                var arr  = JsonConvert.DeserializeObject<System.Collections.Generic.List<PhaseDefinition>>(json);
                if (arr == null)
                {
                    Log.Warn("[GxBrain/Phase] LLM no devolvió array JSON válido en DecomposeIntoPhases.");
                    return null;
                }

                // Backstop de código: no confiar en que el modelo haya obedecido la instrucción
                // "máximo N objeto(s) por fase" — si igual devolvió una fase con más objetos de los
                // que el tier tolera, se parte acá mismo por código (determinístico, no depende de
                // otra llamada al LLM que también podría fallar en un modelo gratuito).
                arr = SplitOversizedPhases(arr, limits.maxObj);

                if (arr.Count < 2)
                {
                    Log.Warn("[GxBrain/Phase] Menos de 2 fases tras la descomposición (y el backstop).");
                    return null;
                }
                Log.Info($"[GxBrain/Phase] {arr.Count} fases generadas.");
                return arr;
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBrain/Phase] DecomposeIntoPhases falló: " + ex);
                return null;
            }
            finally
            {
                _llmClient.TimeoutSeconds = oldTimeout;
            }
        }

        // Devuelve un mensaje de error si el motor de IA no está listo (sin modelo / serve no iniciado);
        // null si está OK. La falta de API key y la falta de cuota se detectan por el error real del LLM
        // (ClassifyLlmError), porque el proveedor las reporta al intentar y eso no da falsos positivos.
    }
}
