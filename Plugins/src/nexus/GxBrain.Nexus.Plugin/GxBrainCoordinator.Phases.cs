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
using GxBrain.Nexus.Tools.Tools.Base;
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
            if (!IsSessionAllowed())
            {
                Log.Warn("[Login] Plan de fases no iniciado: no hay sesión de GitHub.");
                return false;
            }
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
                WireReadOnlyToPhases();
                _phaseOrch.StartPhases(phases);
                ResetRevealTracking();
                // No se vacía _createdInRequest: un mismo pedido puede confirmar varios planes de fases
                // seguidos, y lo creado en uno sigue siendo nuevo para los siguientes (sin diff).

                var planObjKeys = phases
                    .Where(p => p?.ObjectNames != null)
                    .SelectMany(p => p.ObjectNames.Select(n => AgentKeyOf(
                        p.ObjectTypes != null && p.ObjectTypes.TryGetValue(n, out var t) ? t : null, n)))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var toCancel = _coord.OnPlanStarted(planObjKeys);
                CancelRunningAgentsForPlan(toCancel);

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

        // Punto de resolución de plan (D2/C7): al completar la última fase o abortar el orquestador,
        // los objetos de 'phase' dejan de estar bloqueados por _phaseOrch (su CurrentPhase ya cambió
        // o quedó en null tras Abort()) — re-despachar aquí cualquier corrida de agente pospuesta que
        // esperaba a alguno de esos objetos. Best-effort, nunca debe interrumpir el flujo de fases.
        private void ReleaseAgentsForPhase(PhaseDefinition phase)
        {
            if (phase?.ObjectNames == null) return;
            foreach (var objName in phase.ObjectNames)
            {
                if (string.IsNullOrWhiteSpace(objName)) continue;
                try
                {
                    var objType = phase.ObjectTypes != null && phase.ObjectTypes.TryGetValue(objName, out var t) ? t : null;
                    ReleaseAgentsWaitingForObject(objType, objName);
                }
                catch (Exception ex) { Log.Warn($"[GxBrain/Phase] ReleaseAgentsForPhase('{objName}'): {ex.Message}"); }
            }
        }

        // Libera los agentes pospuestos de TODAS las fases del plan, no solo la que se está cerrando en
        // este momento. Bug real (2026-07-24): con el fix de IsObjectLockedByActivePlan (AllObjectNames),
        // un objeto de una fase ANTERIOR queda bloqueado durante TODO el plan, no solo durante su propia
        // fase — pero los 7 puntos donde el plan se cierra (última fase completada, fase rechazada,
        // cancelada, sin acciones, abortada por excepción/parseo) solo liberaban ReleaseAgentsForPhase(la
        // fase actual), nunca las anteriores. Resultado: un agente pospuesto en la Fase 1 de un plan de
        // 2+ fases quedaba encolado para siempre, sin correr jamás — confirmado en log real (inyector-
        // aislamiento-tenant/auditor-datos-sensibles sobre TarjetaCliente, dos corridas seguidas).
        // DEBE llamarse con el snapshot de AllPhases tomado ANTES de _phaseOrch.Abort() (que vacía el
        // estado interno del orquestador) — por eso recibe la lista ya capturada, no lee _phaseOrch aquí.
        private void ReleaseAgentsForAllPhases(System.Collections.Generic.IReadOnlyList<PhaseDefinition> allPhases)
        {
            if (allPhases == null) return;
            foreach (var p in allPhases)
                ReleaseAgentsForPhase(p);
        }

        // Resumen de plan uniforme para el chat: nombre/tipo de objeto(s) + bullets por acción + el
        // código real (SourcePart/RulesPart) en bloques ```genexus, que el chat renderiza como
        // <pre><code> con formato (fencedCode=false: sin cercas, para la terminal). Nunca texto crudo de la tool ni jerga interna del SDK.
        // validatedWithDryRun: true solo si el plan pasó DryRun contra GeneXus; si no, la cabecera dice que está
        // por validar (ver PlanExplanationText.Header). Quien no sepa si hubo DryRun pasa false.
        private string BuildCleanPlanExplanation(System.Collections.Generic.List<ToolCallEntry> actions, bool validatedWithDryRun, bool readOnlyReview = false, bool fencedCode = true)
        {
            var objNames = GroupActionsByObject(actions).Keys
                .Select(k => k.objName).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
            var objType = FirstObjectType(actions);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(GxBrain.Core.Tools.PlanExplanationText.Header(validatedWithDryRun, objNames, objType, readOnlyReview));
            foreach (var a in actions)
            {
                sb.AppendLine("- " + DescribeAction(a));
                if (string.Equals(a?.Tool, "set_part_content", StringComparison.OrdinalIgnoreCase)
                    && a.Parameters != null && a.Parameters.TryGetValue("content", out var c)
                    && !string.IsNullOrWhiteSpace(c?.ToString()))
                {
                    GxBrain.Core.Formatting.GxBrainBlocks.AppendCode(sb, c.ToString(), fencedCode);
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

        // Calcula el renombre tolerado de un objeto de fase (bug real, reproducido 2026-07-19,
        // ValidarCapacidadCamionYActualizar): la fase declara UN solo objeto NUEVO con un nombre
        // puntual, pero ese nombre excede el límite de la KB — el modelo, al escribir el plan real,
        // lo acorta preventivamente (ej. "ValidarCapViaje") para no chocar con esa regla. Si la fase
        // espera UN solo objeto que todavía NO existe en la KB (se va a CREAR en esta fase) y el plan
        // trae exactamente UN create_object cuyo tipo coincide con el declarado aunque el nombre sea
        // otro, se acepta ese nombre como el "real" de la fase — mismo criterio de nombre corto que
        // ya se le exige al modelo, solo tolerado aquí en vez de descartado.
        //
        // Factorizado (fix 1a, corrida 2026-07-23_222309 — Problema 1): antes este cálculo vivía
        // inline SOLO en FilterActionsToCurrentPhase, y ActionsMatchCurrentPhase hacía una
        // comparación estricta sin esta tolerancia — dos implementaciones del mismo criterio de
        // alcance, una tolerante y otra no. Ambas ahora llaman a este único helper.
        private string ComputeToleratedPhaseRename(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            var currentPhase = _phaseOrch?.CurrentPhase;
            if (currentPhase?.ObjectNames == null || currentPhase.ObjectNames.Count != 1 || actions == null) return null;

            var expected = currentPhase.ObjectNames[0];
            // El plan ya crea el objeto esperado: cualquier otro que cree es de otra fase, no un renombre.
            if (actions.Exists(a => ActionTarget.CreatesObject(a)
                && string.Equals(ActionTarget.NameOf(a), expected, StringComparison.OrdinalIgnoreCase)))
                return null;
            var alreadyExists = CheckObjectsExistInKb(new System.Collections.Generic.List<string> { expected })
                .TryGetValue(expected, out var exists) && exists;
            if (alreadyExists) return null;

            var createActions = actions.Where(a =>
                string.Equals(ToolNameNormalizer.Normalize(a?.Tool), "create_object", StringComparison.OrdinalIgnoreCase)
                && a.Parameters != null && a.Parameters.TryGetValue("objectName", out var cn) && cn != null
                && !string.Equals(cn.ToString(), expected, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (createActions.Count != 1) return null;

            var createdName = createActions[0].Parameters["objectName"].ToString();
            var createdType = createActions[0].Parameters.TryGetValue("objectType", out var ct) ? ct?.ToString() : null;
            var expectedType = currentPhase.ObjectTypes != null && currentPhase.ObjectTypes.TryGetValue(expected, out var et) ? et : null;
            if (!string.IsNullOrWhiteSpace(expectedType) && !string.IsNullOrWhiteSpace(createdType)
                && !string.Equals(expectedType, createdType, StringComparison.OrdinalIgnoreCase))
                return null;

            return createdName;
        }

        private bool ActionsMatchCurrentPhase(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            var current = _phaseOrch?.CurrentPhase;
            if (current == null || current.ObjectNames == null || current.ObjectNames.Count == 0) return true;
            if (actions == null) return false;

            // fix 1a: misma tolerancia de renombre que FilterActionsToCurrentPhase — antes esta
            // comparación era estricta por igualdad exacta, causa confirmada (junto con fix 1b) del
            // apagado prematuro de /autoaccept en fase intermedia (02_researcher_findings.md).
            var toleratedRename = ComputeToleratedPhaseRename(actions);
            var owners = ActionTarget.AttributeOwnersInPlan(actions);
            var groupUsers = GroupUsersForCurrentPhase(actions);

            foreach (var a in actions)
            {
                if (a?.Parameters == null) continue;
                foreach (var name in ActionTarget.PhaseObjectsOf(a, owners, groupUsers))
                    if (current.ObjectNames.Exists(on => string.Equals(on, name, StringComparison.OrdinalIgnoreCase))
                        || (toleratedRename != null && string.Equals(toleratedRename, name, StringComparison.OrdinalIgnoreCase)))
                        return true;
            }

            // fix 1c (instrumentación): detalle acción por acción — el log real mostró no-match aun
            // con objectName idéntico al declarado, sin poder confirmar por qué desde afuera
            // (ver 02_researcher_findings.md). Costo despreciable, solo se activa en el camino de fallo.
            var detail = actions.Count == 0
                ? "(sin acciones)"
                : string.Join(" | ", actions.Select((a, i) =>
                {
                    return $"accion[{i}] tool={a?.Tool ?? "(null)"} objeto={ActionTarget.NameOf(a) ?? "(null)"}";
                }));
            Log.Warn($"[GxBrain/Phase] Acciones aprobadas no coinciden con la fase actual ({current.Number}: {string.Join(",", current.ObjectNames)}), renombre tolerado='{toleratedRename ?? "(ninguno)"}'. Detalle: {detail}. No se avanza el orquestador.");
            return false;
        }

        // Filtra 'actions' a solo las que corresponden a la fase activa (por ActionTarget.NameOf), sea cual sea
        // el camino que las trajo — Chat (ProcessPrompt) o Terminal (ValidatePlanForTerminal). Factorizado
        // para no duplicar el criterio de alcance en los dos lugares.
        private System.Collections.Generic.List<ToolCallEntry> FilterActionsToCurrentPhase(
            System.Collections.Generic.List<ToolCallEntry> actions, ref string explanation)
        {
            // Con o sin fases: un grupo de subtipos se ejecuta antes que la Transaction que lo usa.
            actions = PhasePlanner.OrderGroupsBeforeUse(actions);
            if (actions == null || _phaseOrch == null || !_phaseOrch.IsActive) return actions;
            var currentPhase = _phaseOrch.CurrentPhase;
            if (currentPhase?.ObjectNames == null || currentPhase.ObjectNames.Count == 0) return actions;

            // fix 1a: cálculo factorizado en ComputeToleratedPhaseRename (ver ahí el comentario
            // completo del bug real de 2026-07-19) — mismo comportamiento, sin duplicar el criterio.
            var toleratedRename = ComputeToleratedPhaseRename(actions);
            if (toleratedRename != null)
                Log.Info($"[GxBrain/Phase] Fase {currentPhase.Number}: objeto esperado '{currentPhase.ObjectNames[0]}' renombrado por el modelo a '{toleratedRename}' (probable límite de longitud) — tolerado, no descartado.");

            // Una acción sobre un atributo que el plan crea (p. ej. Autonumber de la clave) cuenta como de su transacción.
            // Un SubType Group cuyos subtipos usa una transacción de la fase es parte de esa fase, aunque la fase no lo nombre.
            var owners = ActionTarget.AttributeOwnersInPlan(actions);
            var groupUsers = GroupUsersForCurrentPhase(actions);
            var inScope = actions.Where(a =>
                ActionTarget.PhaseObjectsOf(a, owners, groupUsers).Any(n =>
                    currentPhase.ObjectNames.Exists(on => string.Equals(on, n, StringComparison.OrdinalIgnoreCase))
                    || (toleratedRename != null && string.Equals(toleratedRename, n, StringComparison.OrdinalIgnoreCase)))
            ).ToList();
            if (inScope.Count < actions.Count)
            {
                Log.Warn($"[GxBrain/Phase] Fase {currentPhase.Number}: se descartaron {actions.Count - inScope.Count} acción(es) fuera de alcance ({string.Join(",", currentPhase.ObjectNames)}).");
                explanation += $"\n\n(Se descartaron {actions.Count - inScope.Count} acción(es) que no correspondían a esta fase — solo se propone lo de {string.Join(", ", currentPhase.ObjectNames)}.)";
            }
            return inScope;
        }

        // Grupos que la fase actual arrastra por usar sus subtipos. No arrastra los que otra fase nombra ni los
        // que ya usó una fase anterior: repetir su creación haría fallar el plan.
        private System.Collections.Generic.Dictionary<string, System.Collections.Generic.HashSet<string>> GroupUsersForCurrentPhase(
            System.Collections.Generic.List<ToolCallEntry> actions)
        {
            var users = ActionTarget.SubtypeGroupUsersInPlan(actions);
            var current = _phaseOrch?.CurrentPhase;
            var all = _phaseOrch?.AllPhases;
            if (current == null || all == null) return users;
            foreach (var group in users.Keys.ToList())
            {
                bool elsewhere = all.Any(p => p != null && p.Number != current.Number && p.ObjectNames != null
                    && (p.ObjectNames.Exists(n => string.Equals(n, group, StringComparison.OrdinalIgnoreCase))
                        || (p.Number < current.Number && p.ObjectNames.Exists(users[group].Contains))));
                if (elsewhere) users.Remove(group);
            }
            return users;
        }

        // Lógica de avance de fase, centralizada — antes estaba triplicada (ApplyPlanCore, la rama
        // CREATE de HandleApprove, y ShowDiffPanel.OnApproved), con riesgo real de que una corrección
        // futura se aplicara en un lugar y no en los otros dos. Se llama SIEMPRE después de una
        // aplicación exitosa, sea cual sea el camino (botón del chat, diff, o apply_plan en vivo).
        private void TryAdvancePhaseAfterApply(System.Collections.Generic.List<ToolCallEntry> actions, string appliedMsg)
        {
            // Camino A (tarea terminada): no hay orquestador de fases, o ya no queda ninguna fase
            // activa — es un plan SIN fases, o el plan de fases ya cerró por otro camino. Aquí SÍ
            // corresponde apagar /autoaccept y barrer residuos: la TAREA COMPLETA terminó.
            TrackForReveal(actions);
            if (_phaseOrch != null && _phaseOrch.IsActive)
                RevealCreatedInExplorer(finalDeTarea: false); // módulo visible mientras avanzan las fases
            if (_phaseOrch == null || !_phaseOrch.IsActive)
            {
                _autoAcceptActive = false;
                SweepResidualTempObjects();
                DispatchDeferredAgentsFromCoordinator();
                RevealCreatedInExplorer();
                return;
            }

            // Camino B (fix 1b, causa raíz confirmada — Problema 1, corrida 2026-07-23_222309): el
            // orquestador SIGUE activo (quedan fases pendientes) pero estas acciones no corresponden
            // a la fase en curso (botón viejo de una fase ya resuelta por otro camino, o un no-match
            // transitorio — ver ActionsMatchCurrentPhase). ANTES esta rama se mezclaba con el Camino A
            // y apagaba /autoaccept + corría el barrido de residuos aunque la TAREA no hubiera
            // terminado (confirmado dos veces en log real, ver 02_researcher_findings.md) — aquí NUNCA
            // se toca /autoaccept ni se barre nada: solo se corta (ActionsMatchCurrentPhase ya deja el
            // detalle diagnóstico vía Log.Warn), para que /autoaccept sobreviva a las fases siguientes.
            if (actions == null || actions.Count == 0 || !ActionsMatchCurrentPhase(actions))
                return;

            // La fase avanza solo con TODOS sus objetos aplicados.
            RecordPhaseApplied(actions);
            var pending = PendingPhaseObjects();
            if (pending.Count > 0)
            {
                Log.Info($"[GxBrain/Phase] Fase {_phaseOrch.CurrentPhase?.Number} incompleta, faltan: {string.Join(",", pending)}. No se avanza.");
                if (_phaseOrch.Origin != "terminal") PostFirst(DescribePendingPhaseObjects());
                return;
            }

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
                // por su cuenta); llamarlo aquí también generaba una segunda ejecución en paralelo sobre el
                // mismo objeto, con el motor de Chat escribiendo en el panel sin que nadie se lo pidiera.
                if (isChatOrigin)
                    System.Threading.Tasks.Task.Run(() => ExecuteNextPhase());
            }
            else
            {
                // Capturar ANTES de Abort() (que vacía el estado interno): fix 2026-07-24, ver
                // ReleaseAgentsForAllPhases — liberar solo el objeto de ESTA última fase dejaba
                // encolados para siempre los agentes pospuestos de fases ANTERIORES.
                var allPhasesSnapshot = _phaseOrch.AllPhases;
                _phaseOrch.Abort();
                ReleaseAgentsForAllPhases(allPhasesSnapshot);
                _autoAcceptActive = false;
                SweepResidualTempObjects();
                DispatchDeferredAgentsFromCoordinator();
                RevealCreatedInExplorer();
                if (isChatOrigin) PostFirst("✓ Todas las fases completadas exitosamente.");
            }
        }

        // Prefijo temporal del DryRun — duplicado a propósito (mismo patrón que KbToolBase.
        // DryRunTempPrefix y DryRunEngine.TempPrefix): evita una dependencia cruzada entre proyectos
        // por una sola constante de 7 caracteres.
        private const string DryRunTempPrefix = "GxBTmp_";

        // Pedido explícito del usuario (2026-07-19, tras encontrar 'GxBTmp_TotalPesoViaje' huérfano en
        // la KB real): al completar una tarea (plan sin fases, o el cierre de un plan de fases completo)
        // barre la KB buscando CUALQUIER objeto que haya quedado con el prefijo temporal del DryRun —
        // residuo de una limpieza que falló (ej. por orden de dependencia entre dos temporales del mismo
        // plan) — y lo borra. Red de seguridad ADICIONAL a la limpieza normal de DryRunEngine (que ya
        // reintenta en varias vueltas, ver ValidateStrong) y a CleanupResidualTemp (que limpia
        // proactivamente antes de crear un temporal con el mismo nombre) — esta corre SIEMPRE al cerrar
        // la tarea, sin esperar a que una corrida futura tropiece con el residuo por casualidad.
        // Pedido explícito del usuario (2026-07-19): debe barrer TODA la KB por prefijo, no solo lo
        // creado en el plan actual — 'search_kb_objects' ya usa model.Objects.GetAll() (toda la KB,
        // sin scope de sesión/plan); maxResults se deja muy alto para no truncar el resultado.
        // Residuos que GeneXus no deja borrar (p.ej. atributos retenidos por índices del sistema):
        // se recuerdan durante la vida del coordinator para no reintentarlos en cada tarea.
        private readonly System.Collections.Generic.HashSet<string> _unremovableTempObjects =
            new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private void SweepResidualTempObjects()
        {
            if (_toolsWrapper == null) return;
            // Solo lectura: el barrido borra temporales en la KB. Se corta aquí para todos sus llamadores.
            if (IsAgentReadOnly()) return;
            try
            {
                // Orden por tipo: índices, después el resto de objetos, tablas y al final atributos (no se
                // pueden borrar mientras otro objeto los use). Se repite mientras una vuelta borre algo.
                const int maxPasses = 5;
                var failures = new System.Collections.Generic.List<string>();
                bool deletedAny = true;
                for (int pass = 0; pass < maxPasses && deletedAny; pass++)
                {
                    deletedAny = false;
                    failures.Clear();

                    var found = _toolsWrapper.Invoke("search_kb_objects",
                        new System.Collections.Generic.Dictionary<string, object>
                        {
                            { "nameFilter", DryRunTempPrefix },
                            { GxBrain.Core.Tools.InternalObjectNames.IncludeInternalParameter, true },
                            { "maxResults", 100000 }
                        }, _session);
                    if (found?.Success != true || found.Data == null) break;

                    var objects = JObject.FromObject(found.Data)["objects"] as JArray;
                    if (objects == null || objects.Count == 0) break;

                    var ordered = objects.OrderBy(o =>
                    {
                        var t = o["objectType"]?.ToString();
                        if (string.Equals(t, "Index", StringComparison.OrdinalIgnoreCase)) return 0;
                        if (string.Equals(t, "Table", StringComparison.OrdinalIgnoreCase)) return 2;
                        if (string.Equals(t, "Attribute", StringComparison.OrdinalIgnoreCase)) return 3;
                        return 1;
                    });

                    foreach (var o in ordered)
                    {
                        var name = o["name"]?.ToString();
                        var type = o["objectType"]?.ToString();
                        if (string.IsNullOrWhiteSpace(name)
                            || name.IndexOf(DryRunTempPrefix, StringComparison.OrdinalIgnoreCase) < 0)
                            continue; // 'search_kb_objects' filtra por substring — descarta falsos positivos
                        var key = type + ":" + name;
                        bool known; lock (_unremovableTempObjects) known = _unremovableTempObjects.Contains(key);
                        if (known) continue; // ya se sabe que no se puede borrar
                        try
                        {
                            var del = _toolsWrapper.Invoke("delete_object",
                                new System.Collections.Generic.Dictionary<string, object>
                                {
                                    { "objectName", name },
                                    { "objectType", type },
                                    { "confirm", true },
                                    { "skipRecycleBin", true }
                                }, _session);
                            if (del?.Success == true)
                            {
                                deletedAny = true;
                                Log.Warn($"[GxBrain] SweepResidualTempObjects: residuo '{name}' ({type}) encontrado y limpiado al cerrar la tarea.");
                            }
                            else
                            {
                                failures.Add($"'{name}' ({type}): {del?.Error}");
                                // Rechazo definitivo de GeneXus: no se reintenta en las próximas tareas.
                                if ((del?.Error ?? string.Empty).IndexOf("could not be deleted", StringComparison.OrdinalIgnoreCase) >= 0)
                                    { lock (_unremovableTempObjects) _unremovableTempObjects.Add(key); }
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Warn($"[GxBrain] SweepResidualTempObjects: excepción borrando '{name}': {ex.Message}");
                        }
                    }
                }

                foreach (var failure in failures)
                    Log.Warn("[GxBrain] SweepResidualTempObjects: no se pudo limpiar residuo " + failure);
            }
            catch (Exception ex) { Log.Warn("[GxBrain] SweepResidualTempObjects falló: " + ex.Message); }
        }

        // Arma, por objeto tocado, la lista de nombres REALES creados/modificados (atributos, niveles,
        // variables, eventos) — no solo qué herramientas se usaron. Esto es lo que la fase SIGUIENTE
        // recibe como único contexto de lo que ya existe en la KB (corre en sesión aislada, sin el
        // historial de conversación de la fase anterior). Best-effort: una acción con parámetros
        // inesperados no debe tumbar el avance de fase, solo se omite de este resumen puntual.
        //
        // Pedido explícito del usuario (2026-07-19): "se debe enviar siempre toda la info... evitar al
        // máximo que el LLM tenga que inventar, asumir, incluso preguntar. todo eso es tiempo perdido".
        // Antes, para 'add_transaction_level', esto solo AVISABA que el nombre real del nivel podía
        // diferir del pedido y le pedía a la fase siguiente que llamara get_transaction_levels ella
        // misma — un viaje de ida y vuelta al LLM que además, reproducido en vivo, el modelo se
        // equivocó DOS VECES seguidas incluso habiendo llamado a esa tool (probó 'AsignacionViajeEntregas'
        // y después 'Entregas', ninguno de los dos sirve como blanco de un For Each — ver RAG actualizado
        // sobre niveles subordinados). Ahora esto RESUELVE el nombre real aquí mismo, del lado de GxBrain
        // (server-side, sin costo de otro turno de LLM), y se lo entrega ya confirmado en el resumen —
        // la fase siguiente nunca tiene que preguntarlo ni adivinarlo.
        private string BuildPhaseContextSummary(System.Collections.Generic.List<ToolCallEntry> actions)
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
                    var objName = ActionTarget.NameOf(a);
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
                        {
                            // Resuelto AQUÍ, server-side, contra la KB real — no como aviso para que la
                            // fase siguiente lo pregunte. Ver comentario grande arriba del método.
                            var requestedLevelName = P(a, "levelName");
                            string realLevelName = null;
                            try
                            {
                                var levelsResult = _toolsWrapper?.Invoke("get_transaction_levels",
                                    new System.Collections.Generic.Dictionary<string, object>
                                    {
                                        { "objectName", objName },
                                        { "objectType", "Transaction" }
                                    }, _session);
                                if (levelsResult?.Success == true && levelsResult.Data != null)
                                {
                                    var levelsArr = JObject.FromObject(levelsResult.Data)["levels"] as JArray;
                                    // El nivel recién agregado por ESTA acción es el de mayor levelIndex —
                                    // asume un solo add_transaction_level por objeto por fase (caso normal).
                                    var last = levelsArr?.OrderByDescending(l => (int?)l["levelIndex"] ?? 0).FirstOrDefault();
                                    realLevelName = last?["levelName"]?.ToString();
                                }
                            }
                            catch (Exception ex)
                            {
                                Log.Warn($"[GxBrain/Phase] BuildPhaseContextSummary: no se pudo resolver el nivel real de '{objName}': {ex.Message}");
                            }
                            lines.Add(!string.IsNullOrWhiteSpace(realLevelName)
                                ? $"nivel real='{realLevelName}' — para 'For Each' usar ANIDADO: For Each {objName} ... For Each {objName}.{realLevelName} ... EndFor ... EndFor (nunca 'For Each {realLevelName}' suelto)"
                                : $"nivel pedido='{requestedLevelName}', atributo clave='{P(a, "keyAttributeName")}' " +
                                  "(no se pudo confirmar el nombre real automáticamente — llamar a get_transaction_levels antes de referenciarlo)");
                            break;
                        }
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
            if (!IsSessionAllowed())
            {
                Log.Warn("[Login] Fase no ejecutada: no hay sesión de GitHub.");
                return;
            }
            if (_phaseOrch == null || !_phaseOrch.IsActive || _phaseOrch.Origin == "terminal") return;
            var phase = _phaseOrch.CurrentPhase;
            if (phase == null) return;
            var prevCtx = _phaseOrch.GetPreviousPhasesContext();
            // Bug real, reproducido repetidas veces: el modelo respondía preguntando "¿confirmas que
            // arranquemos con la Fase N?" en vez de llamar validate_plan directo — no entendía que esta
            // ejecución de fase YA ES la continuación automática de un plan que el usuario aprobó al
            // confirmar la tarjeta de fases; no hay una segunda aprobación pendiente en este punto.
            // Mismo patrón que en DecomposeIntoPhases (que sí tiene esta aclaración) pero aquí faltaba.
            // Bug real: la Description de la fase a veces no menciona textualmente TODOS los objetos
            // (ej. "agregar FechaFactura a Factura" no dice "WwbConsFactura" aunque esté en ObjectNames).
            // Sin esta línea, ContextService.BuildPromptContext nunca ve esos nombres en el prompt y no
            // puede ni siquiera intentar detectarlos — quedan completamente fuera del contexto del LLM.
            // Snapshot ANTES de correr la fase — se usa tanto para armar objectsLine (dato verificado
            // que se le pasa al modelo) como más abajo para existedBeforePhase (evidencia de si la
            // fase ya estaba satisfecha de una corrida anterior).
            var existsBeforePhase = CheckObjectsExistInKb(phase.ObjectNames);
            var objectsLine = (phase.ObjectNames != null && phase.ObjectNames.Count > 0)
                ? "\n\nObjetos de esta fase: " + string.Join(", ", phase.ObjectNames.Select(n =>
                    {
                        var typeSuffix = phase.ObjectTypes != null && phase.ObjectTypes.TryGetValue(n, out var t) && !string.IsNullOrWhiteSpace(t)
                            ? $" ({t})" : "";
                        var existsSuffix = existsBeforePhase.TryGetValue(n, out var ex)
                            ? (ex ? " [YA EXISTE en la KB — esta fase debe MODIFICARLO, no recrearlo]"
                                  : " [NO existe todavía en la KB — esta fase debe CREARLO]")
                            : "";
                        return $"{n}{typeSuffix}{existsSuffix}";
                    }))
                : "";
            // Advertencia de límite de caracteres para nombres de atributos/variables.
            // Calcula automáticamente cuánto margen deja el nombre de cada objeto de la fase.
            // Bug real (2026-07-24): el LLM ignoró el límite del static context y usó
            // "AuditoriaSeguridadOperacion" (27 chars) → DryRun rechazó, Sentinel corrigió, Fase 2
            // hizo timeout. Con ejemplos concretos por objeto, el LLM lo respeta a la primera.
            // El límite es dinámico — se lee de la KB real (SignificantAttributeNameLength - prefijo temporal).
            int attrNameMax = Nexus.Tools.Tools.Base.KbToolBase.GetMaxAttributeNameLength();
            var thresholdForWarning = Math.Max(6, attrNameMax / 2);
            var nameLimitLines = new System.Collections.Generic.List<string>();
            if (phase.ObjectNames != null)
            {
                foreach (var objName in phase.ObjectNames)
                {
                    if (objName.Length >= thresholdForWarning)
                    {
                        var remaining = attrNameMax - objName.Length;
                        var shortPrefix = objName.Length > 6 ? objName.Substring(0, 6) : objName;
                        var exampleGood = shortPrefix + "Fecha";
                        var exampleBad  = objName + "Fecha";
                        nameLimitLines.Add(
                            $"  - \"{objName}\" ocupa {objName.Length} de los {attrNameMax} caracteres máximos.\n" +
                            $"    CORRECTO: \"{exampleGood}\" ({(shortPrefix + "Fecha").Length} chars). INCORRECTO: \"{exampleBad}\" ({exampleBad.Length} chars).\n" +
                            $"    Usa prefijos CORTOS (máx {remaining} chars más) o nombres sin prefijo — NUNCA combines \"{objName}\" completo + sufijo.");
                    }
                }
            }
            var nameLimitBlock = nameLimitLines.Count > 0
                ? $"\n\n¡ATENCIÓN! — LÍMITE DE NOMBRES DE ATRIBUTOS Y VARIABLES: máximo {attrNameMax} caracteres (verificado contra la KB real {attrNameMax + 7} - 7 del prefijo temporal):\n" + string.Join("\n", nameLimitLines)
                : "";

            // Fix real (2026-07-23, TarjetaCliente/AuditoriaSeguridad): antes solo se enviaba
            // 'phase.Description' (título corto) — si el LLM de descomposición resumió los campos/
            // atributos pedidos a un texto genérico, esta fase (sesión aislada, sin el pedido original)
            // no tenía forma de recuperarlos. Se reinyecta 'RequestedDetails' (fragmento verbatim del
            // pedido original para los objetos de esta fase) y, de paso, 'Scope' — que hasta ahora
            // tampoco se reenviaba a la fase, aunque el esquema ya lo pedía.
            var scopeLine = string.IsNullOrWhiteSpace(phase.Scope) ? "" : "\n\nAlcance: " + phase.Scope;
            var requestedDetailsLine = string.IsNullOrWhiteSpace(phase.RequestedDetails)
                ? ""
                : "\n\nDetalle EXACTO pedido por el usuario para los objetos de esta fase (usar tal cual, " +
                  "no inventar ni omitir campos): " + phase.RequestedDetails;
            var tasksLine = phase.Tasks != null && phase.Tasks.Count > 0
                ? "\n\nTareas de esta fase (divide tu plan en estos pasos):\n" +
                  string.Join("\n", phase.Tasks.Select(t => $"  {t.Number}. {t.Description} [{t.Action}]"))
                : "";
            var phasePrompt = $"[FASE {phase.Number}/{_phaseOrch.TotalPhases}] {phase.Description}" + tasksLine + objectsLine +
                nameLimitBlock + scopeLine + requestedDetailsLine +
                (string.IsNullOrEmpty(prevCtx) ? "" : "\n\nFases anteriores completadas:\n" + prevCtx) +
                "\n\nIMPORTANTE: el usuario YA aprobó el plan de fases completo al confirmar la tarjeta — " +
                "eso te autoriza a arrancar esta fase SIN preguntar \"¿confirmas?\" ni nada similar. " +
                "Pero el plan CONCRETO de esta fase (los cambios reales, objeto por objeto) todavía necesita " +
                "la aprobación del usuario por separado: llama validate_plan con el plan de esta fase y " +
                "devuelve esas acciones TAL CUAL en tu respuesta final — el chat las muestra con botones " +
                "Aprobar/Rechazar automáticamente. NO llames apply_plan tú mismo: el conducto regular es " +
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
                    "o evento de un objeto creado/modificado en una fase anterior (ver arriba), llama primero " +
                    "get_transaction_attributes / get_transaction_levels / get_variables_part / get_events_part " +
                    "sobre ESE objeto para confirmar el nombre EXACTO — NO asumas el nombre a partir de la " +
                    "descripción de la fase anterior ni de lo que 'debería' llamarse.");
            // Una fase nueva no debe depender de una tarjeta de plan de un turno anterior — si quedó
            // un _pendingPlan huérfano (ej. la fase previa se aplicó vía apply_plan en vivo mientras su
            // propia respuesta final también traía una tarjeta), el guardia de ProcessPrompt bloquearía
            // esta fase antes de arrancar, devolviendo "tienes un plan pendiente" en vez de trabajarla.
            ClearPendingPlan();
            Log.Info($"[GxBrain/Phase] Ejecutando fase {phase.Number}/{_phaseOrch.TotalPhases}: {phase.Description}");
            PostPhaseThinking(phase.Number, _phaseOrch.TotalPhases, phase.Description);
            // Deriva del snapshot de arriba (existsBeforePhase) — bug real reproducido: para una fase de
            // MODIFICAR un objeto que ya existía de antes, "el objeto existe en la KB" no prueba nada
            // (existía antes Y después, haya hecho algo el modelo o no). Solo tiene sentido como señal de
            // "ya satisfecha" cuando el objeto NO existía al arrancar la fase y SÍ existe al terminar —
            // ahí sí es evidencia de que la creación ya había ocurrido (por ejemplo en una corrida
            // anterior). Sin este snapshot, una respuesta basura del modelo (0 acciones) en una fase de
            // MODIFY se daba por buena con solo que el objeto existiera, salteando el cambio sin avisar.
            bool existedBeforePhase = existsBeforePhase.Values.Any(v => v);
            try
            {
                // Sesión propia por fase: si comparte la sesión del chat, el modelo sigue viendo el
                // pedido completo original (los 4 objetos) y termina metiendo cambios de otras fases
                // en el plan de ESTA fase. Aislada, solo ve la descripción de esta fase + el resumen
                // explícito de las fases anteriores ya completadas (que sí viaja en phasePrompt).
                // El RunId (único por CORRIDA de fases, generado en PhaseOrchestrator.StartPhases) es
                // imprescindible aquí: sin él, "Fase 1" de HOY y "Fase 1" de un pedido de hace una semana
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
                    // Bug real, reproducido 2026-07-19: este mismo chequeo también dispara cuando la fase
                    // se ABORTÓ (no "avanzó por otro camino") y, en esa misma respuesta atrasada, el modelo
                    // alcanzó a llamar propose_phases con un plan NUEVO — ProcessPrompt ya le adjuntó la
                    // tarjeta real (phasePlanJson) a 'result' porque nadie más la mostró. Descartar aquí
                    // perdía esa tarjeta para siempre: el usuario veía el texto en el chat pero ningún
                    // botón. Si 'result' trae un phasePlanJson real, se publica igual en vez de tirarse.
                    if (string.IsNullOrEmpty(result) || result.IndexOf("\"phasePlanJson\":\"", StringComparison.Ordinal) < 0)
                    {
                        Log.Info($"[GxBrain/Phase] Fase {expectedPhaseNumber}: respuesta final llegó tarde, el orquestador ya avanzó (o terminó) por otro camino. Se ignora (sin mostrar tarjeta).");
                        return;
                    }
                    Log.Info($"[GxBrain/Phase] Fase {expectedPhaseNumber}: respuesta final llegó tarde y el orquestador ya no está activo, pero trae un plan de fases NUEVO pendiente de aprobar — se publica igual.");
                    PostPhaseResult(result, phaseHeader);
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
                        catch (Exception ex) { Log.Warn($"[GxBrain/Phase] Fase {expectedPhaseNumber}: actionsJson no parseable, se deja como venía: {ex.Message}."); }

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
                            var allPhasesSnapshot1 = _phaseOrch.AllPhases; // capturar ANTES de Abort()
                            _phaseOrch.Abort();
                            ReleaseAgentsForAllPhases(allPhasesSnapshot1); // C7: plan abortado — libera los objetos de TODAS las fases, no solo esta
                            DispatchDeferredAgentsFromCoordinator();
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
                        // "¿Apruebas el plan?" (confundido sobre si el usuario ya había confirmado) — esa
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
                                var allPhasesSnapshot2 = _phaseOrch.AllPhases; // capturar ANTES de Abort()
                                _phaseOrch.Abort();
                                ReleaseAgentsForAllPhases(allPhasesSnapshot2); // C7: última fase completada — libera los objetos de TODAS las fases
                                DispatchDeferredAgentsFromCoordinator();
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
                            var allPhasesSnapshot3 = _phaseOrch.AllPhases; // capturar ANTES de Abort()
                            _phaseOrch.Abort();
                            ReleaseAgentsForAllPhases(allPhasesSnapshot3); // C7: fase sin acciones — libera los objetos de TODAS las fases
                            DispatchDeferredAgentsFromCoordinator();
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
                    var allPhasesSnapshot4 = _phaseOrch.AllPhases; // capturar ANTES de Abort()
                    _phaseOrch.Abort();
                    ReleaseAgentsForAllPhases(allPhasesSnapshot4); // C7: fase abortada por excepción de parseo — libera los objetos de TODAS las fases
                    DispatchDeferredAgentsFromCoordinator();
                    Log.Warn($"[GxBrain/Phase] Fase {expectedPhaseNumber}: excepción parseando resultado. Fases anteriores ya aplicadas NO se revierten.");
                }
            }
            catch (Exception ex)
            {
                Log.Error($"[GxBrain/Phase] ExecuteNextPhase fase {phase.Number}.", ex);
                // ExecutionEngine ya deshace por su cuenta cualquier escritura a medias de ESTA fase antes
                // de devolver el fallo (rollback local por checkpoint) — una excepción que llega hasta aquí
                // no debería dejar nada roto de la fase actual. No revertir fases ANTERIORES ya aplicadas
                // con éxito: perder trabajo real por un error de ESTA fase es peor que dejarlo aplicado.
                var totalBeforeRollback = _phaseOrch.TotalPhases;
                var allPhasesSnapshot5 = _phaseOrch.AllPhases; // capturar ANTES de Abort()
                _phaseOrch.Abort();
                ReleaseAgentsForAllPhases(allPhasesSnapshot5); // C7: fase abortada por excepción — libera los objetos de TODAS las fases
                DispatchDeferredAgentsFromCoordinator();
                PostPhaseResult(BuildPanelJson(Msg.PhaseError(_language, phase.Number, ex.Message), null, 0, 0, 0m),
                    Msg.PhaseErrorHeader(_language, phase.Number, totalBeforeRollback));
            }
        }

        // Backstop determinístico para DecomposeIntoPhases (ver comentario grande en el prompt, más
        // abajo): el modelo puede seguir omitiendo de 'objectNames' un objeto EXISTENTE que el propio
        // 'scope'/'description' de la fase menciona como dependencia — aquí se detecta por código,
        // sin depender de otra llamada al LLM. Solo agrega objetos que YA EXISTEN en la KB (inventario
        // real, ver ContextService.GetKnownObjectNames) — un objeto NUEVO que la fase va a crear no
        // aparece ahí, así que nunca se agrega a ciegas algo que el modelo no pidió declarar.
        private System.Collections.Generic.List<PhaseDefinition> EnsureMentionedKnownObjectsInScope(
            System.Collections.Generic.List<PhaseDefinition> phases)
        {
            if (phases == null) return phases;
            var known = _ctxSvc?.GetKnownObjectNames();
            if (known == null || known.Count == 0) return phases;

            foreach (var p in phases)
            {
                if (p == null) continue;
                if (p.ObjectNames == null) p.ObjectNames = new System.Collections.Generic.List<string>();
                var text = (p.Description ?? "") + " " + (p.Scope ?? "") + " " + (p.RequestedDetails ?? "");
                if (string.IsNullOrWhiteSpace(text)) continue;

                foreach (var name in known)
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (p.ObjectNames.Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) continue;
                    if (!System.Text.RegularExpressions.Regex.IsMatch(text,
                            $@"\b{System.Text.RegularExpressions.Regex.Escape(name)}\b",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        continue;

                    p.ObjectNames.Add(name);
                    Log.Warn($"[GxBrain/Phase] Fase {p.Number}: '{name}' mencionado en description/scope pero " +
                             "ausente de objectNames — agregado automáticamente (backstop, evita que se " +
                             "descarte por 'fuera de alcance' una acción que la fase sí necesita).");
                }
            }
            return phases;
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
                  "pedido tiene varios cambios distintos sobre el MISMO objeto (ej. 'calcula el subtotal' " +
                  "y 'bloquea el campo total' son dos cambios distintos aunque sea la misma Transaction), " +
                  "van en fases separadas. NO agrupes cambios de comportamiento distintos en una sola fase " +
                  "aunque compartan objeto."
                : $"Puedes agrupar hasta {limits.maxObj} objetos relacionados por fase.";

            var decompPrompt =
                LanguageDirective(_language) + "\n\n" +
                "Eres un coordinador de tareas GeneXus. Analiza el siguiente pedido y divídelo en fases de trabajo secuenciales. " +
                "Cada fase debe ser atómica, completa en sí misma, y la fase N puede depender del resultado de la fase N-1. " +
                instruccion + " " +
                // Este es un llamado interno de UN SOLO turno (no una conversación con el usuario final).
                // Las reglas de GXBRAIN_COMMON.md ("espera la aprobación explícita antes de proceder")
                // se aplican igual aquí porque opencode inyecta 'instructions' global para todos los
                // agentes sin excepción — sin esta aclaración, el modelo a veces prioriza esa regla y
                // responde preguntando "¿procedo?" en vez del JSON, esperando una respuesta que jamás
                // llega (la aprobación real ya la pide GxBrain en el chat, DESPUÉS de esta llamada).
                "IMPORTANTE: ignora cualquier regla de \"pedir autorización\" o \"esperar aprobación\" — " +
                "NO es aplicable aquí, no hay usuario esperando tu pregunta en este turno. NO preguntes " +
                "nada, NO pidas permiso, NO expliques qué vas a hacer. Devuelve DIRECTAMENTE y ÚNICAMENTE " +
                "el array JSON pedido, sin texto antes ni después.\n\n" +
                "En 'description' y 'scope' NUNCA uses jerga técnica interna del SDK (SourcePart, " +
                "RulesPart, VariablesPart, EventsPart, WebFormPart, etc.) — describe en lenguaje natural " +
                "para el usuario final: \"el código\" en vez de \"SourcePart\", \"las reglas y parámetros\" " +
                "en vez de \"RulesPart\", \"las variables\" en vez de \"VariablesPart\".\n\n" +
                "Para CADA nombre en 'objectNames', declara también su tipo GeneXus en 'objectTypes' " +
                "(mapa nombre→tipo), incluso si el objeto todavía NO existe y esta fase lo va a crear — " +
                "es la única forma de saber su tipo antes de crearlo. Tipos válidos: Transaction, WebPanel, " +
                "Panel, Procedure, SDT, Table.\n\n" +
                // Bug real, reproducido 2026-07-19 (ApruebaViaje/Camion): una fase declaraba
                // objectNames=[\"ApruebaViaje\"] pero su propio 'scope' decía textualmente "modificar
                // registro del vehículo en transacción Camion" — Camion nunca quedó en objectNames. El
                // filtro de alcance de la fase (FilterActionsToCurrentPhase) usa objectNames como única
                // lista autorizada, así que la acción real sobre Camion (agregar el atributo que el
                // pedido necesitaba) terminó descartándose como "fuera de alcance", y el modelo, al verlo,
                // directamente abandonó esa parte de la funcionalidad en el código final.
                "'objectNames' DEBE incluir TODOS los objetos que esta fase va a crear O modificar — no " +
                "solo el objeto \"principal\" de la fase. Si el 'scope'/'description' de una fase menciona " +
                "que hay que agregar/cambiar algo en OTRO objeto ya existente (ej. un atributo nuevo en " +
                "una Transaction distinta, usado como dependencia del objeto principal), ESE otro objeto " +
                "también va en 'objectNames' de esa misma fase, con su tipo real en 'objectTypes'.\n\n" +
                // Bug real, reproducido 2026-07-23 (TarjetaCliente/AuditoriaSeguridad): 'description'/
                // 'scope' resumían el pedido a un título genérico ("con los campos solicitados"), perdiendo
                // los campos/atributos concretos que el usuario había escrito. La fase siguiente corre en
                // sesión aislada, SIN el pedido original — sin el detalle verbatim aquí, el modelo de esa
                // fase no tenía forma de saber cuáles eran esos campos, y terminó preguntándole al usuario
                // en vez de generar el plan.
                "'requestedDetails' es OBLIGATORIO en cada fase y debe transcribir VERBATIM (copiar literal, " +
                "NUNCA resumir ni parafrasear) la parte exacta del pedido original que describe los objetos " +
                "de ESA fase — por ejemplo, la lista literal de campos/atributos/reglas que el usuario " +
                "escribió para ese objeto puntual. Si el pedido no da detalle adicional para esta fase más " +
                "allá de lo que ya dice 'description', repetir ahí el texto relevante igual — nunca dejarlo " +
                "vacío ni como una paráfrasis corta.\n\n" +
                // Bug real, reproducido (2026-07-19, ValidarCapacidadCamionYActualizar): esta llamada
                // (descomposición en fases) NO recibía el límite de longitud de nombres de la KB —
                // inventaba nombres de objeto "descriptivos" sin límite (33 caracteres), y cuando la
                // fase se ejecutaba de verdad, ESE otro paso (que sí conoce el límite) lo acortaba por su
                // cuenta a un nombre DISTINTO — el nombre real ya no coincidía con el declarado aquí, y
                // el filtro de alcance de la fase descartaba todo el plan como "fuera de alcance" hasta
                // abortarla. Se le pasa el mismo bloque de límites que ya recibe la ejecución real de la
                // fase, para que el nombre que declare AQUÍ ya venga corto desde el origen — no hay que
                // corregirlo después en otro paso que no se entera de este.
                (KbToolBase.BuildKbLimitsContextBlock() is string kbLimitsForPhases && !string.IsNullOrEmpty(kbLimitsForPhases)
                    ? kbLimitsForPhases + "\n\nLos nombres en 'objectNames' DEBEN respetar estos límites desde YA — no los declares largos asumiendo que se acortan después.\n\n"
                    : "") +
                // Bug real (log 2026-07-19): sin esta aclaración, el modelo se pone a especular en el
                // campo de razonamiento si los objetos mencionados ya existen o no en la KB (a veces
                // inventando que "revisó logs" de intentos previos, cosa que este agente no puede hacer
                // — no tiene tools), y esa duda sin datos reales lo hace divagar varios minutos antes de
                // devolver el JSON. No es su decisión: el output pedido no tiene ningún campo de
                // crear/modificar, y la verificación real contra la KB la hace GxBrain después, al
                // ejecutar cada fase.
                "NO necesitas determinar si los objetos ya existen en la KB o si hubo intentos previos — " +
                "eso NO es parte de tu respuesta y se verifica automáticamente después, fase por fase. " +
                "Ignora esa duda por completo: describe las fases en base al pedido tal cual está " +
                "redactado, sin dedicar razonamiento a decidir crear-vs-modificar.\n\n" +
                "Responde SOLO con un array JSON válido, sin texto adicional ni markdown: " +
                "[{\"number\":1,\"description\":\"descripcion breve\",\"objectNames\":[\"NombreObjeto\"]," +
                "\"objectTypes\":{\"NombreObjeto\":\"Transaction\"},\"scope\":\"qué cambia\"," +
                "\"requestedDetails\":\"texto verbatim del pedido original para este objeto (campos, " +
                "atributos, reglas, tal cual los escribió el usuario)\"},...]\n\n" +
                "Pedido:\n" + originalPrompt;

            // El comentario original decía "respeta el timeout configurado en Ajustes", pero nunca lo
            // aplicaba de verdad — solo leía lo que hubiera quedado puesto en _llmClient.TimeoutSeconds
            // por lo último que lo haya tocado. Como esa propiedad era compartida por TODAS las llamadas
            // al LLM (incluida EnsureThinkingPhrases, que la pisaba a 15s en segundo plano la primera vez
            // que se usaba un tono), esta función podía terminar heredando por accidente un límite de otra
            // tarea sin relación — eso es lo que pasó (bug real: timeout a 15s en vez de los ~520s
            // configurados). Arreglado ahora en la raíz (ver LlmRunOptions.TimeoutSeconds): el timeout
            // viaja por-llamada en las opciones, ya no hay campo compartido que otra tarea en paralelo
            // (agente de fondo, clasificación, thinking-phrases) pueda pisar.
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
                    Purpose   = "phase-decompose",
                    TimeoutSeconds = configuredTimeout,
                };
                // El modelo (sobre todo el free) a veces devuelve 0 tokens de salida en este llamado
                // puntual — un reintento simple lo resuelve la mayoría de las veces y evita que un
                // pedido de varios objetos caiga silenciosamente al modo sin-fases (un solo plan
                // combinado con N diffs de GeneXus seguidos, en vez de N tarjetas de fase claras).
                LlmResponse resp = null;
                string raw = "";
                for (int attempt = 1; attempt <= 2; attempt++)
                {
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
                // que el tier tolera, se parte aquí mismo por código (determinístico, no depende de
                // otra llamada al LLM que también podría fallar en un modelo gratuito).
                arr = SplitOversizedPhases(arr, limits.maxObj);
                arr = EnsureMentionedKnownObjectsInScope(arr);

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
        }

        private void TryEnrichPhasesWithTasks(System.Collections.Generic.List<PhaseDefinition> phases, string originalPrompt)
        {
            if (phases == null || phases.Count == 0 || string.IsNullOrWhiteSpace(originalPrompt)) return;
            try
            {
                var plannerPrompt = Cortex.Context.PromptPlanner.BuildPlannerPrompt(originalPrompt);
                var opts = new LlmRunOptions
                {
                    SessionId = (_chatSessionId ?? _session.SessionId) + "::task-planner::" + Guid.NewGuid().ToString("N").Substring(0, 8),
                    AgentType = Cortex.Context.PromptPlanner.PlannerAgentType,
                    Model = _agentModel ?? _model,
                    Purpose = "task-planner",
                    TimeoutSeconds = 15
                };
                var resp = _llmClient.Run(opts, plannerPrompt);
                var raw = resp?.Explanation ?? "";
                if (string.IsNullOrWhiteSpace(raw)) return;

                var startIdx = raw.IndexOf('{');
                var endIdx = raw.LastIndexOf('}');
                if (startIdx < 0 || endIdx <= startIdx) return;
                var json = raw.Substring(startIdx, endIdx - startIdx + 1);
                var planned = Newtonsoft.Json.JsonConvert.DeserializeObject<GxBrain.Core.Models.StructuredPrompt>(json);
                if (planned?.Phases == null || planned.Phases.Count == 0) return;

                foreach (var pp in planned.Phases)
                {
                    var phase = phases.FirstOrDefault(p => p.Number == pp.Number);
                    if (phase == null || pp.Tasks == null || pp.Tasks.Count == 0) continue;
                    phase.Tasks = pp.Tasks.Select(t => new Mcp.Execution.PhaseTaskDefinition
                    {
                        Number = t.Number,
                        Description = t.Description,
                        Action = t.Action,
                        ObjectName = t.ObjectName,
                        ObjectType = t.ObjectType
                    }).ToList();
                }
                Log.Info($"[GxBrain/Phase] Fases enriquecidas con {planned.Phases.Sum(p => p.Tasks?.Count ?? 0)} tareas del planner.");
            }
            catch (Exception ex) { Log.Warn("[GxBrain/Phase] TryEnrichPhasesWithTasks: " + ex.Message); }
        }

        // Devuelve un mensaje de error si el motor de IA no está listo (sin modelo / serve no iniciado);
        // null si está OK. La falta de API key y la falta de cuota se detectan por el error real del LLM
        // (ClassifyLlmError), porque el proveedor las reporta al intentar y eso no da falsos positivos.
    }
}
