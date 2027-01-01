using System;
using System.Linq;
using System.Threading;
using GxBrain.Core.Localization;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Memory.SqlServer;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Panel;
using GxBrain.Nexus.Plugin.Mcp.Diff;
using Artech.Architecture.UI.Framework.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    // Mecánica interna de aplicar un plan ya validado: detección de "ya aplicado" (caché), ejecución
    // directa (CREATE) vs. diff bloqueante (MODIFY/DELETE), y el filtro lecturas/escrituras. Los
    // handlers de cara al terminal MCP (validate_plan, apply_plan, propose_phases, ...) viven en
    // GxBrainCoordinator.Plan.cs — este archivo es lo que corre DESPUÉS de que el plan ya se aprobó.
    public partial class GxBrainCoordinator
    {
        private static bool IsPlanTool(string tool)      => IsApplyPlanTool(tool) || IsValidatePlanTool(tool);
        private static bool IsApplyPlanTool(string tool)
            => string.Equals(ToolNameNormalizer.Normalize(tool), "apply_plan", StringComparison.OrdinalIgnoreCase);
        private static bool IsValidatePlanTool(string tool)
            => string.Equals(ToolNameNormalizer.Normalize(tool), "validate_plan", StringComparison.OrdinalIgnoreCase);

        // Clave de "plan ya aplicado": por CONTENIDO del plan (sirve igual para chat y terminal).
        private static string AppliedKey(System.Collections.Generic.List<ToolCallEntry> actions)
            => "applied:" + CacheRepository.ComputeHash(
                   JsonConvert.SerializeObject(actions ?? new System.Collections.Generic.List<ToolCallEntry>(), Formatting.None));

        // ¿Este plan ya se aplicó antes? Se registra en la tabla de caché, así persiste entre sesiones.
        // La caché es por CONTENIDO del plan (hash de las acciones) — ciega a que el usuario haya
        // borrado el objeto manualmente DESPUÉS de esa aplicación real. Sin el chequeo de abajo, un
        // create_object legítimo (recrear algo que se borró a mano) se salteaba en silencio para
        // siempre, porque el mismo texto de plan siempre hashea igual. Bug real, reproducido en vivo
        // (2026-07-22, KB de prueba): AuditoriaSeguridad se había creado y luego se
        // borró a mano; un pedido posterior idéntico devolvió "ya se aplicó antes" sin tocar la KB.
        private bool PlanAlreadyApplied(System.Collections.Generic.List<ToolCallEntry> actions, out string savedResult)
        {
            savedResult = null;
            if (_cache == null) return false;
            try
            {
                if (!_cache.TryGet(AppliedKey(actions), out savedResult) || string.IsNullOrEmpty(savedResult))
                    return false;
                bool hasCreate = actions != null && actions.Exists(a => string.Equals(a?.Tool, "create_object", StringComparison.OrdinalIgnoreCase));
                if (hasCreate)
                {
                    // Un plan que CREA algo es el único caso donde se puede verificar físicamente contra
                    // la KB con una sola consulta barata (¿el objeto existe?). Para MODIFY/DELETE no hay
                    // un chequeo igual de directo (verificar "el código sigue teniendo este cambio
                    // puntual" no es una consulta simple), así que ahí se sigue confiando en la caché sin
                    // reverificar — decisión explícita del usuario (2026-07-22): nunca afirmar "ya
                    // aplicado" sin poder respaldarlo con un chequeo real cuando ese chequeo es posible.
                    if (PlanCreateTargetsMissing(actions))
                    {
                        Log.Info("[GxBrain] PlanAlreadyApplied: la caché decía aplicado, pero el/los objeto(s) que el plan crea ya no existen en la KB (borrado manual) — se ignora la caché, se reaplica.");
                        return false;
                    }
                    savedResult = "(desde caché, verificado ahora contra la KB real que el objeto sigue existiendo) " + savedResult;
                }
                // Mismo criterio para un plan que BORRA: si el objeto existe hoy (se volvió a crear después del
                // borrado registrado), la caché quedó vieja. Bug real (2026-12-30, KB de prueba GX16): un
                // borrado idéntico a uno anterior respondió "ya se aplicó antes ... Cambios aplicados" y el
                // objeto seguía en la KB.
                if (PlanDeleteTargetsPresent(actions))
                {
                    Log.Info("[GxBrain] PlanAlreadyApplied: la caché decía aplicado, pero un objeto que el plan borra existe hoy en la KB — se ignora la caché, se reaplica.");
                    return false;
                }
                return true;
            }
            catch (Exception ex) { Log.Warn("[GxBrain] PlanAlreadyApplied: " + ex.Message); return false; }
        }

        // true si alguna acción create_object del plan apunta a un objeto que HOY no existe en la KB
        // — señal de que la caché de "aplicado" quedó desactualizada por un borrado manual posterior.
        // Sin KB activa no se puede verificar: se asume que la caché sigue siendo válida (no invalidar
        // por las dudas, mismo criterio conservador que el resto de los chequeos best-effort de este
        // archivo).
        private bool PlanCreateTargetsMissing(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            if (actions == null) return false;
            try
            {
                var model = UIServices.KB?.CurrentKB?.DesignModel;
                if (model == null) return false;
                foreach (var a in actions)
                {
                    if (!ActionTarget.CreatesObject(a)) continue;
                    var name = ActionTarget.NameOf(a);
                    if (name == null) continue;
                    var exists = KbLookup.ByName(model, name).Any();
                    if (!exists) return true;
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] PlanCreateTargetsMissing: " + ex.Message); }
            return false;
        }

        // true si alguna acción delete_object del plan apunta a un objeto que HOY existe en la KB (mismo nombre
        // y, si la acción lo trae, mismo tipo). Sin KB activa no se puede verificar: false, como arriba.
        private bool PlanDeleteTargetsPresent(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            if (actions == null) return false;
            try
            {
                var model = UIServices.KB?.CurrentKB?.DesignModel;
                if (model == null) return false;
                foreach (var a in actions)
                {
                    if (!string.Equals(ToolNameNormalizer.Normalize(a?.Tool), "delete_object", StringComparison.OrdinalIgnoreCase)) continue;
                    var name = ActionTarget.NameOf(a);
                    if (name == null) continue;
                    var type = ActionTarget.TypeOf(a);
                    var exists = KbLookup.ByName(model, name)
                        .Any(o => ActionTarget.SameSdkType(o.TypeDescriptor?.Name, type));
                    if (exists) return true;
                }
            }
            catch (Exception ex) { Log.Warn("[GxBrain] PlanDeleteTargetsPresent: " + ex.Message); }
            return false;
        }

        // Marca un plan como aplicado (con su resultado limpio) para no reaplicarlo en el futuro.
        private void MarkPlanApplied(System.Collections.Generic.List<ToolCallEntry> actions, string resultText)
        {
            if (_cache == null) return;
            try { _cache.Set(AppliedKey(actions), string.IsNullOrEmpty(resultText) ? Msg.PlanApplied(_language) : resultText); }
            catch (Exception ex) { Log.Warn("[GxBrain] MarkPlanApplied: " + ex.Message); }
        }

        // El modelo devolvió validate_plan / apply_plan como acción del envelope. RESUELVE las acciones YA
        // VALIDADAS para mostrarlas en el chat con botones (NO aplica aquí; aplica HandleApprove al confirmar).
        // Devuelve (acciones, explicación). validate_plan o sin plan → lista vacía + texto informativo.
        private (System.Collections.Generic.List<ToolCallEntry>, string) ResolvePlanActionsForChat(ToolCallEntry planAction,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var tool     = ToolNameNormalizer.Normalize(planAction.Tool);
            var argsJson = JsonConvert.SerializeObject(planAction.Parameters ?? new System.Collections.Generic.Dictionary<string, object>(), Formatting.None);
            var empty    = new System.Collections.Generic.List<ToolCallEntry>();

            // validate_plan en el envelope: validar y mostrar el plan como texto (informativo, sin botones).
            // origin="chat" fijo: este camino SOLO se usa desde ResolvePlanActionsForChat (el Chat).
            if (IsValidatePlanTool(tool))
                return (empty, SanitizeHistoryText(ValidatePlanForTerminal(argsJson, callerOrigin: "chat")));

            // apply_plan: resolver las acciones (por planId guardado o inline).
            string planId = null;
            try { planId = (string)JObject.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson)["planId"]; }
            catch (Exception ex) { Log.Warn("[GxBrain] Argumentos sin planId legible: " + ex.Message); }

            System.Collections.Generic.List<ToolCallEntry> actions;
            if (!string.IsNullOrWhiteSpace(planId) && _validatedPlans.TryGetValue(planId, out var stored))
                actions = stored;
            else
                actions = ExtractActionsFromArgs(argsJson);

            if (actions == null || actions.Count == 0)
                return (empty, Msg.PlanAlreadyExecutedOrExpired(_language));

            // Validar/corregir antes de mostrar el plan al usuario. cancellationToken: mismo turno que
            // "Detener" puede cortar (ver ProcessPrompt) — sin propagarlo aquí, un apply_plan/validate_plan
            // devuelto por el modelo COMO ACCIÓN en su respuesta final corría este DryRun/Sentinel con un
            // token que nunca se cancela, así que el botón no tenía efecto y el plan igual se mostraba.
            var vc = ValidateAndCorrect(actions, "", cancellationToken);
            if (vc.Item1.Count == 0)
                return (empty, Msg.PlanFailedValidation(_language, vc.Item2));

            return (vc.Item1, vc.Item2);
        }

        // Aplica un plan YA validado. CREATE → ejecuta directo. MODIFY/DELETE → diff (bloqueante) y aplica al aprobar.
        private ToolResult ApplyPlanCore(System.Collections.Generic.List<ToolCallEntry> actions, bool isCreate)
        {
            // Solo lectura: no se escribe; se entrega la guía (o la revisión) del plan en vez de un error.
            if (IsAgentReadOnly()) return ToolResult.Ok(new { applied = false, message = ReadOnlyApplyText(null, actions) });
            if (_execEngine == null) return ToolResult.Fail(Msg.WritePipelineNotInitialized(_language));
            if (actions == null || actions.Count == 0) return ToolResult.Ok(new { applied = false, message = Msg.NoActionsToApply(_language) });

            // Ver comentario igual en ApplyPlanForTerminal: el DryRun previo prueba contra un objeto
            // temporal, no contra el real — un plan que toca un objeto inexistente sin crearlo pasa el
            // DryRun igual mostrando "ejecutable" y termina en diff/ejecución rota. Cortar aquí cubre
            // TODOS los que llaman a ApplyPlanCore (FlushPendingBatch incluido), no solo el llamador directo.
            if (FindObjectMissingCreate(actions, out var missingObject))
                return ToolResult.Fail(Msg.PlanMissingCreateShort(_language, missingObject));

            // Nota: la caché / "ya aplicado" es SOLO del chat de GeneXus. En el terminal opencode ya maneja
            // eso por su cuenta, así que aquí no se aplica ningún guard ni marcado de caché.
            // Regla del proyecto: CREATE nunca lleva diff (no hay "antes" que comparar). MODIFY/DELETE
            // sí. La aprobación de un CREATE pasa por la tarjeta de plan del chat (ver ApplyPlanForTerminal:
            // ya no llega aquí sin que el usuario haya aprobado esa tarjeta primero).
            ToolResult result;
            string appliedMsg;
            // Solo lo que realmente se escribió cuenta para el avance de fase (un diff rechazado no).
            var applied = new System.Collections.Generic.List<ToolCallEntry>();
            if (isCreate || IsDirectExecuteOnly(actions) || !RequiresDiff(actions))
            {
                var swApply = System.Diagnostics.Stopwatch.StartNew();
                var exec = ExecuteAndTrack(actions);
                swApply.Stop();
                if (exec.Success) { RunPostApply(actions); applied.AddRange(actions); }
                appliedMsg = isCreate
                    ? Msg.CreatedTools(_language, string.Join(", ", exec.ExecutedTools))
                    : Msg.ChangesApplied(_language);
                // Lo que ve el usuario sale en el formato GxBrain (bloque de acción); appliedMsg sigue igual
                // para el resumen interno entre fases.
                var touched = GxBrain.Core.Tools.TouchedTargets.Of(actions);
                var userMsg = GxBrain.Core.Formatting.GxBrainBlocks.Action(Msg.WroteToKb(_language), new[]
                {
                    GxBrain.Core.Formatting.GxBrainBlocks.Done(Msg.AppliedObjectsStep(_language, touched, swApply.Elapsed.TotalSeconds))
                });
                result = exec.Success
                    ? ToolResult.Ok(new { applied = true, message = userMsg })
                    : ToolResult.Fail((exec.Error ?? "error") + (exec.RolledBack ? Msg.RolledBackSuffix(_language) : ""));
            }
            else
            {
                // Un diff por objeto, construido SOLO con las acciones de ESE objeto — antes se armaban
                // todos los diffs juntos y se filtraban después comparando objectType como string. Si una
                // acción del objeto traía objectType vacío (el modelo lo omite a veces) y otra del MISMO
                // objeto sí lo traía, el filtro nunca matcheaba y el panel se abría con 0 diffs ("diff
                // vacío") aunque el cambio propuesto fuera real y sustancial.
                var report = new GxBrain.Core.Tools.PlanApplyReport(actions);
                var groups = DeleteBatch.MergeGroups(GroupActionsByObject(actions));
                ToolResult finalResult = null;
                foreach (var kv in groups)
                {
                    var objActions = kv.Value;
                    var objName = kv.Key.objName;
                    var objType = ResolveObjectTypeIfEmpty(objName, kv.Key.objType, objActions);
                    var objDiffs = DiffBuilder.MergeByObject(_diffBuilder != null
                        ? _diffBuilder.Build(_session, objActions)
                        : Enumerable.Empty<DiffResult>());

                    // Red de seguridad: si este grupo terminó sin NINGÚN diff real que mostrar (por
                    // cualquier causa — hoy resuelta la de table_manage_index('list'), pero esto cubre
                    // cualquier otra combinación futura que llegue aquí sin texto que comparar), abrir
                    // la ventana igual solo confunde (queda vacía, el usuario no sabe qué aprobar). El
                    // usuario YA aprobó el plan en la tarjeta anterior — se ejecuta directo, mismo
                    // camino que CREATE (que tampoco muestra diff).
                    if (objDiffs == null || objDiffs.Count == 0)
                    {
                        var exec = ExecuteAndTrack(objActions);
                        if (exec.Success) { RunPostApply(objActions); applied.AddRange(objActions); }
                        finalResult = exec.Success
                            ? ToolResult.Ok(new { applied = true, message = Msg.ChangesApplied(_language) })
                            : ToolResult.Fail((exec.Error ?? "error") + (exec.RolledBack ? Msg.RolledBackSuffix(_language) : ""));
                        if (exec.Success) report.Applied(objActions); else report.Failed(objName, finalResult.Error);
                        continue;
                    }

                    finalResult = ShowDiffBlocking(objName, objType, objDiffs, objActions);
                    if (WasApplied(finalResult)) { applied.AddRange(objActions); report.Applied(objActions); }
                    else if (finalResult?.Success == true) report.Rejected(objName);
                    else report.Failed(objName, finalResult?.Error);
                }
                // Si se escribió algo, el informe nombra cada objeto; 'applied' solo es true si se escribió todo.
                // Si no se escribió nada, vale el resultado del último (rechazo o error).
                var reportText = report.Message(_language);
                result = reportText != null
                    ? ToolResult.Ok(new { applied = report.AllApplied, message = reportText })
                    : finalResult ?? ToolResult.Ok(new { applied = true });
                appliedMsg = Msg.ChangesApplied(_language);
            }

            // Sin esto, cuando el modelo aplica vía apply_plan (MCP directo, camino Terminal) en vez de
            // los botones del chat, la fase se aplicaba de verdad a la KB pero el orquestador nunca se
            // enteraba — seguía esperando un plan que ya se había ejecutado y terminaba abortando/
            // revirtiendo un trabajo que en realidad había salido bien.
            if (result != null && result.Success)
                TryAdvancePhaseAfterApply(applied, appliedMsg);
            return result;
        }

        private static bool WasApplied(ToolResult result)
        {
            if (result?.Success != true || result.Data == null) return false;
            try { return (bool)(JObject.FromObject(result.Data)["applied"] ?? false); }
            catch (Exception ex) { Log.Warn("[GxBrain] Resultado sin la forma esperada, se asume no aplicado: " + ex.Message); return false; }
        }

        // Muestra el diff en GeneXus y BLOQUEA hasta que el usuario apruebe o rechace (camino Terminal).
        // Al aprobar → ejecuta y aplica a la KB. Al rechazar → no toca nada.
        private ToolResult ShowDiffBlocking(string objName, string objType,
            System.Collections.Generic.List<DiffResult> diffs, System.Collections.Generic.List<ToolCallEntry> actions)
        {
            // Exclusión atómica (migrado de 'volatile bool', mismo patrón que _batchFlushInProgress
            // D3/C5): verificación y toma en un solo paso — evita que dos hilos lean "libre" a la vez y
            // ambos abran ventana de diff (bug potencial, nunca reproducido en producción pero con el
            // mismo defecto estructural que sí se reprodujo para _batchFlushInProgress).
            if (Interlocked.CompareExchange(ref _diffInProgress, 1, 0) != 0)
            {
                Log.Warn("[GxBrain] ShowDiffBlocking — ya hay un diff en curso, rechazando segunda llamada.");
                return ToolResult.Fail(Msg.DiffAlreadyPending(_language));
            }
            try
            {
                return ShowDiffBlockingCore(objName, objType, diffs, actions);
            }
            finally
            {
                Interlocked.Exchange(ref _diffInProgress, 0);
                SyncReadOnlyAfterOperation();
            }
        }

        private ToolResult ShowDiffBlockingCore(string objName, string objType,
            System.Collections.Generic.List<DiffResult> diffs, System.Collections.Generic.List<ToolCallEntry> actions)
        {
            // /autoaccept (pedido explícito del usuario 2026-07-19, alcance "planes + diff"): en vez de
            // abrir la ventana y bloquear esperando el click del usuario, aplica directo — mismo camino
            // que ejecuta panel.OnApproved más abajo, sin mostrar ninguna ventana ni esperar nada.
            // Un grupo de objetos nuevos (ver RequiresDiff) sigue el mismo camino: no hay "antes" que mostrar.
            bool onlyNew = !RequiresDiff(actions);
            if (_autoAcceptActive || onlyNew)
            {
                if (_readonly) return ToolResult.Fail(Msg.ReadOnlyModeActive(_language));
                Log.Info(onlyNew
                    ? $"[GxBrain] '{objName}' se creó en este pedido: se aplica sin diff."
                    : $"[GxBrain] /autoaccept: auto-aprobando diff de '{objName}' sin abrir ventana.");
                try
                {
                    var exec = ExecuteAndTrack(actions);
                    var outcomeAuto = exec.Success
                        ? ToolResult.Ok(new { applied = true, message = Msg.UserApprovedDiff(_language, string.Join(", ", exec.ExecutedTools)) })
                        : ToolResult.Fail((exec.Error ?? "error") + (exec.RolledBack ? Msg.RolledBackSuffix(_language) : ""));
                    if (_chatTurnActive)
                    {
                        PostFirst(exec.Success
                            ? Msg.ChangesAppliedCheck(_language, string.Join(", ", exec.ExecutedTools))
                            : Msg.ErrorApplyingCross(_language, (exec.Error ?? "") + (exec.RolledBack ? Msg.RolledBackSuffix(_language) : "")));
                        if (exec.Success) PostActionSummary(actions);
                    }
                    if (exec.Success) { RunPostApply(actions); }
                    return outcomeAuto;
                }
                catch (Exception ex)
                {
                    Log.Error("[GxBrain] ShowDiffBlocking aplicado sin ventana.", ex);
                    return ToolResult.Fail(ex.Message);
                }
            }

            // _diffInProgress ya se tomó (CAS) en el wrapper ShowDiffBlocking — se libera allá, en su
            // finally. Este método (Core) corre siempre dentro de esa exclusión.
            var ui = GxBrainPackage.UiSyncContext;
            ToolResult outcome = null;
            GxBrainDiffPanel diffPanel = null;
            var done = new ManualResetEventSlim(false);
            // Set() seguro: el usuario puede aprobar/rechazar DESPUÉS del timeout (done ya liberado).
            Action safeSet = () => { try { done.Set(); } catch (ObjectDisposedException) { } };
            Action show = () =>
            {
                try
                {
                    Log.Info($"[GxBrain] ShowDiffBlocking.show en thread={Thread.CurrentThread.ManagedThreadId} (UI esperado={GxBrainPackage.UiThreadId}).");
                    if (_currentDiffPanel != null)
                    {
                        try { UIServices.ToolWindows.CloseToolWindow(_currentDiffPanel.Id); }
                        catch (Exception ex) { Log.Warn("[GxBrain] ShowDiffBlocking ClosePrev: " + ex.Message); }
                        _currentDiffPanel = null;
                    }
                    var panel = new GxBrainDiffPanel(objName ?? Msg.ObjectsLabel(_language), objType ?? "", diffs, _readonly);
                    diffPanel = panel;
                    _currentDiffPanel = panel;
                    panel.OnApproved = () =>
                    {
                        _currentDiffPanel = null;
                        if (_readonly) { outcome = ToolResult.Fail(Msg.ReadOnlyModeActive(_language)); safeSet(); return; }
                        try
                        {
                            var exec = ExecuteAndTrack(actions);
                            outcome = exec.Success
                                ? ToolResult.Ok(new { applied = true, message = Msg.UserApprovedDiff(_language, string.Join(", ", exec.ExecutedTools)) })
                                : ToolResult.Fail((exec.Error ?? "error") + (exec.RolledBack ? Msg.RolledBackSuffix(_language) : ""));
                            // Solo postear al panel de Chat si este diff lo disparó el motor embebido de
                            // Chat (turno en curso). Si vino de Terminal, no hay turno de Chat activo y no
                            // corresponde escribir nada en ese panel.
                            if (_chatTurnActive)
                            {
                                PostFirst(exec.Success
                                    ? Msg.ChangesAppliedCheck(_language, string.Join(", ", exec.ExecutedTools))
                                    : Msg.ErrorApplyingCross(_language, (exec.Error ?? "") + (exec.RolledBack ? Msg.RolledBackSuffix(_language) : "")));
                                if (exec.Success) PostActionSummary(actions);
                            }
                            if (exec.Success) { RunPostApply(actions); }
                        }
                        catch (Exception ex)
                        {
                            Log.Error("[GxBrain] ShowDiffBlocking OnApproved.", ex);
                            outcome = ToolResult.Fail(ex.Message);
                        }
                        finally { safeSet(); }
                    };
                    panel.OnRejected = () =>
                    {
                        _currentDiffPanel = null;
                        outcome = ToolResult.Ok(new { applied = false, message = Msg.UserRejectedDiff(_language) });
                        if (_chatTurnActive) PostFirst(Msg.ChangesRejected(_language));
                        safeSet();
                    };
                    UIServices.ToolWindows.AddMdiToolWindow(panel, true);
                }
                catch (Exception ex)
                {
                    Log.Error("[GxBrain] ShowDiffBlocking.", ex);
                    outcome = ToolResult.Fail(Msg.CouldNotOpenDiff(_language, ex.Message));
                    safeSet();
                }
            };
            DispatchToUi(ui, show);

            done.Wait();
            try { done.Dispose(); } catch { }

            if (diffPanel != null)
            {
                DispatchToUi(ui, () =>
                {
                    try { diffPanel.CloseWebView(synchronous: true); }
                    catch (Exception ex) { Log.Warn("[GxBrain] ShowDiffBlocking CloseWebView: " + ex.Message); }
                    try { UIServices.ToolWindows.CloseToolWindow(diffPanel.Id); }
                    catch (Exception ex) { Log.Warn("[GxBrain] ShowDiffBlocking CloseToolWindow: " + ex.Message); }
                });
            }

            return outcome ?? ToolResult.Fail(Msg.NoDiffResult(_language));
        }

        // Ejecuta directo (sin aprobación/diff) las actions que son de LECTURA y devuelve solo las de ESCRITURA.
        // Defensa ante el LLM que pone lecturas (ej. open_kb_objects) en el plan: abrir/leer no necesita aprobación.
        private System.Collections.Generic.List<ToolCallEntry> ExecuteReadsKeepWrites(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            var writes = new System.Collections.Generic.List<ToolCallEntry>();
            if (actions == null) return writes;
            if (_toolsWrapper == null) return actions;   // pipeline aún no listo: no filtrar

            foreach (var a in actions)
            {
                if (a == null) continue;
                var tool = ToolNameNormalizer.Normalize(a.Tool);
                // Las tools sintéticas del plan (validate_plan / apply_plan) NO están en el registro:
                // no son lecturas. Hay que preservarlas para que ProcessPrompt las rutee al flujo de plan.
                if (IsPlanTool(tool) || _toolsWrapper.IsWriteTool(tool))
                {
                    a.Tool = tool;
                    writes.Add(a);
                }
                else
                {
                    Log.Info($"[GxBrain] ExecuteReadsKeepWrites: '{tool}' tratada como lectura (IsWriteTool=false) — se ejecuta inline y se descarta del plan.");
                    try { _toolsWrapper.Invoke(tool, a.Parameters ?? new System.Collections.Generic.Dictionary<string, object>(), _session); }
                    catch (Exception ex) { Log.Warn("[GxBrain] lectura inline '" + tool + "' falló: " + ex.Message); }
                }
            }
            return writes;
        }
    }
}
