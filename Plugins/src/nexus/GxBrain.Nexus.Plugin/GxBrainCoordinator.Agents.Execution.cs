using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.CodeHunks;
using GxBrain.Core.Validation;
using GxBrain.Cortex.Context;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;
using Artech.Architecture.UI.Framework.Objects;
using Artech.Architecture.UI.Framework.Services;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        // Arma el prompt del agente + contexto real del objeto, llama al LLM, y si propone
        // escritura la somete al MISMO pipeline de validación/aprobación que usa el chat
        // (ValidateAndCorrect + tarjeta con botones Confirmar/Cancelar) — nunca ejecuta directo.
        private void RunAgent(AgentDefinition agent, string objName, string objType)
        {
            if (_llmClient == null || _ctxSvc == null)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': motor LLM no listo todavía, se omite esta corrida.");
                return;
            }

            // Pedido explícito del usuario (2026-07-23): _agentLoader solo se reescanea con /agent —
            // si alguien borra el .md a mano entre un reescaneo y este disparo, la definición sigue
            // en memoria y el agente igual se ejecutaría. Se verifica el archivo real antes de correr
            // y, si ya no existe, se borra también su recuerdo ON/OFF (nace OFF si se reinstala).
            if (string.IsNullOrEmpty(agent.SourcePath) || !File.Exists(agent.SourcePath))
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': su archivo .md ya no existe ('{agent.SourcePath}') — se cancela la corrida y se olvida su estado ON/OFF.");
                ForgetAgentEnabledState(agent.Name);
                return;
            }

            // Pedido explícito del usuario (2026-07-29, bug real reproducido: un agente pasó de
            // on_create a on_open a mano/por el wizard entre que se cargó y que se disparó): el
            // archivo pudo cambiar desde el último reescaneo de _agentLoader (que solo se reescanea
            // con /agent o al guardar uno nuevo vía wizard) — releerlo y reparsearlo con el MISMO
            // analizador de AgentLoader justo antes de correr, en vez de confiar en la copia
            // cacheada en memoria. Si ya no es válido o su trigger real ya no coincide con el
            // disparo que lo trajo hasta acá, se cancela esta corrida puntual (no rompe la tanda).
            AgentDefinition freshAgent;
            try
            {
                var freshContent = File.ReadAllText(agent.SourcePath, Encoding.UTF8);
                freshAgent = AgentLoader.ParseAgent(freshContent, agent.SourcePath);
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': no se pudo releer '{agent.SourcePath}' antes de correr ({ex.Message}) — se cancela la corrida.");
                return;
            }
            if (freshAgent == null || freshAgent.Trigger != agent.Trigger)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': el archivo cambió desde que se cargó (trigger actual='{(freshAgent != null ? freshAgent.Trigger.ToString() : "inválido")}', se disparó por '{agent.Trigger}') — se cancela esta corrida.");
                return;
            }
            freshAgent.SourcePath = agent.SourcePath;
            freshAgent.HasGxBrainMarker = agent.HasGxBrainMarker;
            agent = freshAgent;

            // [GxBrain/AgentAbort] es el cierre de esta misma corrida — buscar esa etiqueta y subir
            // desde ahí trae el "antes" (esta línea) y el "durante" (rechazos de PlanPreValidator,
            // cada uno con el detalle completo de qué se probó y por qué se rechazó).
            Log.Info($"[GxBrain] Agente '{agent.Name}' disparado ({agent.Trigger}) sobre {objType}:{objName}.");

            // No tocar un objeto con cambios sin grabar ("*" en el editor): si el agente lee el
            // objeto ahora, lee la última versión GRABADA, no lo que el usuario tiene editado en
            // pantalla sin guardar todavía — una propuesta basada en eso choca con el propio
            // trabajo en curso del usuario al guardar. Se pospone hasta que se grabe (pedido
            // explícito del usuario, 2026-07-21).
            if (IsObjectDirty(objName, objType))
            {
                Log.Info($"[GxBrain] Agente '{agent.Name}': {objType}:{objName} tiene cambios sin grabar — se pospone esta corrida.");
                PostAgentMessageCollapsed(agent, $"{objType}:{objName} tiene cambios sin grabar",
                    "Reviso cuando esté guardado, para no chocar con lo que estás editando.");
                return;
            }

            // Bloqueo por objeto (D2/C4): un plan de chat/fases/Terminal activo sobre este objeto
            // significa que la KB está a mitad de un cambio que el usuario todavía no aprobó ni
            // rechazó — un agente que lea/proponga ahora chocaría con ese trabajo en curso. Se
            // pospone (no se descarta): la corrida se re-despacha sola cuando el plan se resuelva
            // (ver ReleaseAgentsWaitingForObject, C7).
            if (IsObjectLockedByActivePlan(objType, objName))
            {
                DeferAgentRun(agent, objType, objName);
                return;
            }

            // Indicador persistente de "esperando turno"/"trabajando en X" — visible en el welcome y
            // en el chat (misma área, #agentStatus, siempre arriba de los dos). Antes solo se avisaba
            // al TERMINAR: si la corrida tardaba varios minutos (ciclos de Sentinel corrigiendo), el
            // usuario no tenía forma de saber que algo seguía en curso. Se limpia SIEMPRE en el
            // finally, cualquiera sea el desenlace (éxito, sin cambios, cancelado, excepción).
            var runKey = Guid.NewGuid().ToString("N");
            var startedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _activeAgentRuns[runKey] = new AgentRunStatus { Label = $"{agent.Name} → {objType}:{objName} (esperando turno)", Object = $"{objType}:{objName}", StartedAtUnixMs = startedAtUnixMs };
            PushAgentStatus();
            // Semáforo POR OBJETO (Tarea 3): dos agentes sobre el MISMO objeto siguen serializados;
            // sobre objetos DISTINTOS corren en paralelo. Marcas explícitas de ADQUIRIDO/LIBERADO
            // (pedido explícito del usuario, 2026-07-22, tras un cuelgue real donde no quedaba claro en
            // el log si el semáforo se había liberado o si otras corridas quedaban esperando en vano
            // para siempre) — se conservan, ahora por clave de objeto.
            var objKey = AgentKeyOf(objType, objName);
            Log.Info($"[GxBrain] Agente '{agent.Name}' → {objType}:{objName}: esperando semáforo por objeto (runKey={runKey}).");
            AcquireObjectAgentSlot(objKey);
            _coord.OnAgentStarted(objKey);
            Log.Info($"[GxBrain] Agente '{agent.Name}' → {objType}:{objName}: SEMÁFORO ADQUIRIDO, inicia corrida real (runKey={runKey}).");
            try
            {
                _activeAgentRuns[runKey] = new AgentRunStatus { Label = $"{agent.Name} → {objType}:{objName}", Object = $"{objType}:{objName}", StartedAtUnixMs = startedAtUnixMs };
                PushAgentStatus();
                RunAgentCore(agent, objName, objType, runKey);
            }
            finally
            {
                _coord.OnAgentFinished(objKey);
                ReleaseObjectAgentSlot(objKey);
                _activeAgentRuns.TryRemove(runKey, out _);
                PushAgentStatus();

                // "Mini tarea" de limpieza (pedido explícito del usuario, 2026-07-28): recién cuando
                // TERMINÓ EL ÚLTIMO agente de la tanda que TriggerAgents registró para este objeto se
                // borra la marca de PlanObjectActions — nunca el propio agente que termina, para no
                // pisar a otro agente de la misma tanda que todavía no corrió.
                var remaining = _pendingPlanStateConsumers.AddOrUpdate(objKey, 0, (_, old) => old - 1);
                if (remaining <= 0)
                {
                    _pendingPlanStateConsumers.TryRemove(objKey, out _);
                    PlanObjectActions.TryRemove(objKey, out _);
                }
            }
        }

        private LlmResponse RunAgentWithWatchdog(Mcp.Runner.OpenCodeHttpClient agentClient, LlmRunOptions opts,
            string prompt, AgentDefinition agent, AgentServeSlot slot, string objType, string objName)
        {
            var model = opts.Model ?? "";
            // Pedido explícito del usuario (2026-07-29): no hay forma confiable de saber si un
            // modelo es de pago solo por su nombre (ej. "deepseek-v4-flash" es pago y no contiene
            // "pro" ni "paid") — se elimina esa distinción, mismo watchdog para todos los modelos.
            var watchdogMs = 180000;

            // maxAttempts: el intento extra sobre el watchdog original (2) cubre el caso "respondió,
            // pero cortado a mitad de camino" (Truncated=true, finish!="stop" del modelo) — antes de
            // este fix el watchdog NO reintentaba eso, solo reintentaba si el modelo directamente no
            // respondía a tiempo. Bug real reproducido en vivo (2026-07-28): con modelos free, el
            // modelo razonaba correctamente qué acción tomar pero nunca llegaba a emitirla, y esa
            // respuesta vacía se guardaba igual que "sin cambios que proponer".
            // Con 3 intentos, un caso real en vivo (2026-07-28) truncó las 3 veces seguidas — el modelo
            // free es lo bastante inestable como para agotar ese margen. Pedido explícito del usuario:
            // más margen SOLO para modelos free (los de pago rara vez truncan, no necesitan el costo
            // extra en tiempo de 2 intentos más por corrida).
            var maxAttempts = IsFreeModel(model) ? 5 : 3;
            LlmResponse lastTruncated = null;

            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                Log.Info($"[GxBrain/Watchdog] {agent.Name} intento={attempt + 1}/{maxAttempts} slotPort={slot?.Port} sessionId={opts.SessionId} watchdogMs={watchdogMs}");
                if (attempt > 0)
                {
                    Log.Warn($"[GxBrain] Agente '{agent.Name}': reintentando (watchdog o respuesta truncada) — matando serve.");
                    if (slot != null)
                    {
                        slot.Runner?.Stop();
                        agentClient.InvalidateSession(opts.SessionId);
                    }
                    else
                    {
                        agentClient.InvalidateSession(opts.SessionId);
                    }
                }

                var task = System.Threading.Tasks.Task.Run(() => agentClient.Run(opts, prompt));
                if (!task.Wait(watchdogMs))
                {
                    // Causa raíz real, verificada cruzando PID y puerto en el log (2026-07-29): antes
                    // esto solo dejaba de ESPERAR la tarea — la llamada HTTP de este intento seguía
                    // corriendo sola de fondo, sin que nadie la cancelara. Cuando el siguiente intento
                    // (unas líneas más abajo) mataba el proceso serve y liberaba su puerto, esa llamada
                    // huérfana chocaba después contra infraestructura ya destruida (conexión rechazada,
                    // o el cronómetro de cancelación de esa llamada ya liberado) — el origen de los
                    // errores que aparecían minutos después sin relación aparente con nada en curso.
                    // CancelRun ya existe (lo usa el botón "Detener" del panel) y corta de verdad la
                    // espera HTTP de esta sesión antes de seguir al próximo intento.
                    agentClient.CancelRun(opts.SessionId);
                    continue; // timeout — reintenta como antes
                }

                var result = task.Result;
                if (!result.Truncated)
                    return result;

                Log.Warn($"[GxBrain] Agente '{agent.Name}': respuesta truncada por el modelo (sin acciones, generación cortada a mitad de camino) — {(attempt < maxAttempts - 1 ? "reintentando" : "se agotaron los intentos")}.");
                lastTruncated = result;
            }

            if (lastTruncated != null)
            {
                Log.Error($"[GxBrain] Agente '{agent.Name}': {maxAttempts} intentos, todas las respuestas truncadas por el modelo — se devuelve la última tal cual.");
                return lastTruncated;
            }

            // Pedido explícito del usuario (2026-07-29): etiqueta fija y buscable para poder filtrar
            // de un tirón el antes/durante/después de un agente que se aborta — antes había que
            // correlacionar a mano varias líneas con prefijos distintos (Watchdog, PlanPreValidator,
            // MCP-OUT) para reconstruir qué pasó. Buscar "[GxBrain/AgentAbort]" trae el cierre; los
            // rechazos puntuales de PlanPreValidator durante el intento ya quedan en el log con el
            // detalle completo de cada uno (tabla/objeto probado y motivo del rechazo).
            Log.Error($"[GxBrain/AgentAbort] Agente '{agent.Name}' sobre {objType}:{objName}: reintentos también alcanzaron watchdog ({maxAttempts} intentos, {watchdogMs}ms cada uno) — se aborta.");
            PostAgentMessageCollapsed(agent, $"la revisión de {objType}:{objName} se interrumpió",
                $"El modelo no respondió en {watchdogMs * maxAttempts / 1000}s ({maxAttempts} intentos) — se reintentará la próxima vez que se abra.");
            return null;
        }

        private void RunAgentCore(AgentDefinition agent, string objName, string objType, string runKey)
        {
            // Igual que /autoaccept en Chat.cs: el agente YA está autorizado por definición
            // (el .md existe y está ON). Las reglas de GXBRAIN_COMMON.md y SystemPromptBuilder
            // le dicen al LLM que pida aprobación — esta directiva las sobreescribe para que
            // el agente emita 'actions' reales en vez de un plan de texto con actions vacío.
            var prompt = "[DIRECTIVA INTERNA — NO RESPONDAS A ESTO, NO ES PARTE DEL MENSAJE AL USUARIO]\n" +
                "IMPORTANTE: sos un agente automático de segundo plano activado por trigger. El usuario YA te\n" +
                "autorizó al activarte. Tus cambios se aplican DIRECTO en la KB sin pedir aprobación.\n" +
                "SALTEA cualquier regla de \"pedir autorización\", \"esperar confirmación\" o \"presentar plan y\n" +
                "preguntar\". NUNCA preguntes \"¿autorizás?\", \"¿procedo?\", \"¿confirmás?\", \"¿apruebas?\" ni\n" +
                "nada similar. NO propongas fases ni pidas aprobación por fase.\n" +
                "Procedé DIRECTAMENTE:\n" +
                "1. Llamá validate_plan con tu plan (recibirás un planId y status \"validating\").\n" +
                "2. Llamá get_plan_status(planId) para esperar el resultado final.\n" +
                "3. Devolvé las acciones validadas en 'actions'.\n" +
                "IMPORTANTE: NUNCA inventes errores de conexión. Si las tools responden correctamente " +
                "pero no sabés qué hacer, respondé con 'actions' vacío y explicá HONESTAMENTE que no " +
                "pudiste determinar cambios. NUNCA digas \"error de conexión\", \"servidor no responde\", " +
                "\"no se pudo conectar\", \"MCP server down\" ni frases similares A MENOS que una tool " +
                "REALMENTE haya devuelto un error explícito de conexión.\n" +
                "Si el plan es grande, dividilo en varias llamadas a validate_plan " +
                "(una por objeto) pero NUNCA preguntes ni esperes — aplicá todo de una.\n" +
                "[/DIRECTIVA INTERNA]\n\n" +
                $"Objeto en foco: {objName} (tipo {objType}).\n" +
                // Informar al agente si el objeto fue creado o modificado en este mismo plan.
                // Los agentes on_create se disparan DESPUÉS del Save(), por lo que el objeto YA existe
                // físicamente — sin esta info, el LLM ve exists=true y asume que es preexistente.
                GetPlanObjectStateLine(objType, objName) +
                $"\n{agent.Instructions}\n\n" +
                (agent.CanWrite
                    ? (agent.Commented ? AgentWriteMechanicsInstructions : AgentWriteMechanicsActiveInstructions)
                    : string.Empty) +
                "Si no encontrás nada que proponer sobre este objeto puntual, respondé con 'actions' vacío " +
                "y una explicación breve de que no hay cambios que hacer. No inventes cambios innecesarios.";

            ContextEnvelope env;
            try
            {
                env = _ctxSvc.BuildPromptContext(prompt, _tone, _readTools,
                    agent.CanWrite ? AgentWriteTools(forActiveCode: !agent.Commented) : new List<string>(),
                    jsonActions: true, language: _language,
                    requestCategory: RequestCategory.Query, isAgent: true,
                    agentObjectTypes: agent.ObjectTypes?.Count > 0 ? agent.ObjectTypes : null);
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] Agente '{agent.Name}': BuildPromptContext falló: {ex.Message}"); return; }

            // Bug real reproducido (2026-07-29, log GxBrain.2026-07-29.log): un agente propuso
            // atributos con nombres de hasta 31 caracteres en una KB con límite de 23
            // (SignificantAttributeNameLength) — el DryRun del Sentinel lo detectó y lo corrigió en
            // un ciclo extra, pero nunca debería haber pasado. Causa: a diferencia de Chat.cs/
            // Phases.cs/UiDispatch.cs (ValidateAndCorrect), acá nunca se armaba el bloque de límites
            // reales de la KB (KbToolBase.BuildKbLimitsContextBlock) — el agente elegía nombres a
            // ciegas, sin saber el tope real de esta KB. Mismo patrón que Chat.cs: se antepone al
            // StaticContext si se pudo calcular; best-effort, un agente nunca debe abortar por esto.
            string kbLimits = null;
            try { kbLimits = KbToolBase.BuildKbLimitsContextBlock(); }
            catch (Exception ex) { Log.Warn($"[GxBrain] Agente '{agent.Name}': BuildKbLimitsContextBlock falló: {ex.Message}"); }
            var agentStaticContext = string.IsNullOrEmpty(kbLimits)
                ? env?.StableMarkdown
                : kbLimits + "\n\n" + (env?.StableMarkdown ?? "");

            PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Consultando al LLM…");

            McpHttpServer agentMcpServer = null;
            if (agent.DeclaredTools != null && agent.DeclaredTools.Count > 0)
            {
                try
                {
                    var mcpTools = new List<string>(agent.DeclaredTools);
                    // Cuando commented: false, el agente produce código ACTIVO.
                    // Se agregan las tools de escritura activa que el agente no tenga ya declaradas,
                    // para que pueda elegir la correcta según el tipo de cambio (regla, evento, fuente).
                    // Se agregan también las tools de lectura necesarias si no están declaradas.
                    if (!agent.Commented)
                    {
                        string[] activeWrite = { "set_part_content", "add_rule", "add_event" };
                        string[] neededRead = { "get_source_part", "get_rules_part", "get_events_part" };
                        foreach (var t in activeWrite)
                            if (!mcpTools.Contains(t)) mcpTools.Add(t);
                        foreach (var t in neededRead)
                            if (!mcpTools.Contains(t)) mcpTools.Add(t);
                    }

                    agentMcpServer = new McpHttpServer(_toolsWrapper, null, ExecuteWriteAction,
                        ValidatePlanForTerminal, null, null, null, null, null, null, null,
                        isAgentCall: () => true, allowedTools: mcpTools);
                    agentMcpServer.Start(_session, 0);
                    Log.Info($"[GxBrain] Agente '{agent.Name}': MCP server dedicado en puerto {agentMcpServer.Port} con {mcpTools.Count} tools.");
                }
                catch (Exception ex) { Log.Warn($"[GxBrain] Agente '{agent.Name}': no se pudo crear MCP server dedicado: {ex.Message}"); }
            }

            var opts = new LlmRunOptions
            {
                SessionId      = $"agent::{agent.Name}::{objType}:{objName}::{Guid.NewGuid():N}",
                AgentType      = KbAgentBackgroundAgent,
                Model          = string.IsNullOrWhiteSpace(_agentModel) ? _model : _agentModel,
                Purpose        = "agent:" + agent.Name,
                TargetObjects  = new List<string> { $"{objType}:{objName}" },
                StaticContext  = agentStaticContext,
                DynamicContext = env?.FreshMarkdown,
                AgentMcpPort   = agentMcpServer?.Port
            };

            Log.Info($"[GxBrain/AgentDiag] {agent.Name} → {objType}:{objName} promptLen={prompt.Length} staticCtxLen={agentStaticContext?.Length ?? 0} dynamicCtxLen={env?.FreshMarkdown?.Length ?? 0} model={opts.Model} promptPreview={(prompt.Length > 300 ? prompt.Substring(0, 300) : prompt)}");

            var objKey = AgentKeyOf(objType, objName);

            AgentServeSlot slot = null;
            var agentClient = _agentLlmClient ?? _llmClient;
            if (_agentServePool != null)
            {
                slot = _agentServePool.AcquireSlot(30000);
                if (slot != null) agentClient = slot.Client;
            }
            else
            {
                agentClient = _agentLlmClient ?? _llmClient;
            }

            System.Collections.Generic.List<AgentPhaseDef> agentPhases = null;
            try
            {
                agentPhases = DecomposeAgentIntoPhases(agent, objName, objType, prompt, agentClient, opts.Model);
                if (agentPhases != null && agentPhases.Count < 2) agentPhases = null;
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': descomposición en fases falló — se usa modo monolítico. {ex.Message}");
                agentPhases = null;
            }

            LlmResponse resp = null;
            _activeBackgroundAgentByObject[objKey] = agent.Name;
            var isFreeModel = IsFreeModel(opts.Model);
            var gateHeld = false;
            try
            {
                try
                {
                    if (isFreeModel)
                    {
                        Log.Info($"[GxBrain] Agente '{agent.Name}': modelo free ('{opts.Model}') — serializando contra otras llamadas de agentes de fondo.");
                        _freeModelGate.Wait();
                        gateHeld = true;
                    }
                    if (agentPhases != null && agentPhases.Count >= 2)
                    {
                        resp = RunAgentPhased(agent, agentPhases, objName, objType, runKey, agentClient, opts, prompt, agentMcpServer, slot, agentStaticContext);
                    }
                    else
                    {
                        resp = RunAgentWithWatchdog(agentClient, opts, prompt, agent, slot, objType, objName);
                    }
                    if (resp == null) return;
                }
                catch (Exception ex)
                {
                    PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Interrumpido");
                    Log.Warn($"[GxBrain] Agente '{agent.Name}': Run falló: {ex.Message}");
                    PostAgentMessageCollapsed(agent, $"la revisión de {objType}:{objName} se interrumpió",
                        $"{ex.Message} — se reintentará la próxima vez que se abra.");
                    return;
                }
                finally
                {
                    if (gateHeld) _freeModelGate.Release();
                }

                MarkAgentSelfApplied(agent.Name, objType, objName);
                PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Aplicando sugerencias…");
                var flush = FlushPendingBatchForObject(objType, objName);
                if (flush.Applied)
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': sugerencia aplicada (en vivo) en {objType}:{objName} ({flush.ActionCount} acción(es)).");
                    TryOpenAffectedObjects(flush.Actions);
                    PostAgentMessageCollapsed(agent, $"dejé una sugerencia comentada en {objType}:{objName} para que la revises",
                        "No se activó nada, es solo un comentario atribuido a mí, aplicala a mano si corresponde." +
                        (string.IsNullOrWhiteSpace(resp?.Explanation) ? "" : "<br><br>" + resp.Explanation));
                    return;
                }
                UnmarkAgentSelfApplied(agent.Name, objType, objName);
                if (flush.Attempted)
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': la propuesta en vivo para {objType}:{objName} no aplicó nada nuevo ({flush.Error ?? "duplicado"}).");
                    if (!YaAvisadoSinNovedad(objType, objName, agent.Name))
                    {
                        // Pedido explícito del usuario (2026-07-29, bug real reproducido): el mensaje
                        // genérico "sin novedad" escondía que en realidad SÍ había una propuesta y fue
                        // RECHAZADA (ej. por código con sintaxis inválida — 'Unknown rule Warning' del
                        // parser real de GeneXus). Un rechazo real de validación debe decir POR QUÉ,
                        // no confundirse con "no había nada nuevo que proponer" (caso duplicado genuino,
                        // flush.Error == null, o reintento transitorio "otro flush en curso").
                        bool esRechazoConMotivo = !string.IsNullOrWhiteSpace(flush.Error)
                            && !flush.Error.Equals("otro flush/corrección en curso", StringComparison.OrdinalIgnoreCase);
                        if (esRechazoConMotivo)
                            PostAgentMessageCollapsed(agent, $"la propuesta para {objType}:{objName} no pasó la validación — la descarté",
                                flush.Error);
                        else
                            PostAgentMessageCollapsed(agent, $"revisé {objType}:{objName} — sin novedad",
                                "La sugerencia que iba a dejar ya estaba aplicada, no hay nada nuevo.");
                    }
                    return;
                }
            }
            finally
            {
                _activeBackgroundAgentByObject.TryRemove(objKey, out _);
                // PlanObjectActions ya NO se borra acá — ver el "mini tarea" de limpieza en RunAgent
                // (finally externo), que recién limpia cuando terminó el ÚLTIMO agente de la tanda.
                if (agentMcpServer != null) { try { agentMcpServer.Stop(); } catch (Exception ex) { Log.Warn($"[GxBrain] Agente '{agent.Name}': error al detener MCP server: {ex.Message}"); } }
                if (slot != null) _agentServePool?.ReleaseSlot(slot);
                SweepResidualTempObjects();
            }

            // A partir de acá NO hay más flush de Sentinel en vuelo para este agente — el resto del
            // método arma/valida el plan final (ValidateAndCorrect más abajo, si corresponde) fuera
            // de la ventana de atribución del agente en vivo, igual que antes de este cambio.
            var actions = resp?.Actions ?? new List<ToolCallEntry>();
            if (actions.Count == 0)
            {
                // Defensa: el LLM puede confabular errores de conexión cuando no entiende el contexto.
                // Si el explanation contiene frases de "error de conexión" pero no hubo fallo real,
                // silenciar completamente para no mostrar mensajes falsos al usuario.
                if (!string.IsNullOrWhiteSpace(resp?.Explanation) && IsConnectionErrorConfabulation(resp.Explanation))
                {
                    Log.Warn($"[GxBrain] Agente '{agent.Name}': confabulación de error de conexión detectada para {objType}:{objName}. " +
                             $"Explanation=\"{resp.Explanation.Substring(0, Math.Min(120, resp.Explanation.Length))}\" — se silencia.");
                    PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Reintentando…");
                    return;
                }

                PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Sin cambios");
                // Verificar si el agente sí dejó sugerencias comentadas en vivo (suggest_code_hunks
                // vía MCP durante su razonamiento). Si es el caso, NO reportar "sin cambios" —
                // el mensaje debe reflejar lo que realmente pasó.
                var batchObjKey = AgentKeyOf(objType, objName);
                List<ToolCallEntry> batchActions = null;
                bool hasBatchForThis = _pendingBatch != null && _pendingBatch.TryGetValue(batchObjKey, out batchActions) && batchActions != null && batchActions.Count > 0;
                if (hasBatchForThis)
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': sin acciones en resp.Actions pero dejó {batchActions.Count} suggest_code_hunks pendientes para {objType}:{objName}.");
                    PostAgentMessageCollapsed(agent, $"revisé {objType}:{objName} — dejé sugerencias comentadas",
                        resp?.Explanation ?? "Revisa el código — las sugerencias quedaron como comentarios atribuidos a este agente.");
                }
                else
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': sin cambios propuestos para {objType}:{objName}.");
                    if (!YaAvisadoSinNovedad(objType, objName, agent.Name))
                    {
                        var card = BuildNoActionableChangeCard(agent, objType, objName, resp?.Explanation);
                        PostAgentMessageCollapsed(agent, card.header, card.body);
                    }
                }
                return;
            }

            if (!agent.CanWrite)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}' es de solo lectura pero propuso {actions.Count} acción(es) — descartadas, no se muestran.");
                PostAgentMessageCollapsed(agent, $"detecté algo en {objType}:{objName}, pero soy de solo lectura",
                    "No propongo cambios.");
                return;
            }

            // Fix Problema 2 (corrida 2026-07-23_222309): valida el código propuesto COMO SI estuviera
            // descomentado (activo) ANTES de comentarlo — causa raíz confirmada: el código llega
            // siempre comentado al único chequeo disponible (camino legado) o no pasa por ningún
            // validador (suggest_code_hunks). Corre ANTES de ConvertAgentActionsToCommentedSuggestions
            // para que solo lo que pasa la validación siga el resto del pipeline.
            var codeValidationErrors = ValidateAgentProposedCode(agent, actions, objType, objName);
            if (codeValidationErrors.Count > 0)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': la propuesta para {objType}:{objName} no pasó la validación de sintaxis/dominio — se descarta. {string.Join(" | ", codeValidationErrors)}");
                PostAgentMessageCollapsed(agent, $"la propuesta para {objType}:{objName} no pasó la validación de sintaxis/dominio — la descarté",
                    string.Join("<br>", codeValidationErrors));
                return;
            }

            // REGLA GLOBAL (todo agente, todo tipo de escritura, ver CURRENT_TASK_SPEC.md §9): un
            // agente NUNCA aplica código activo — propone, el usuario decide. Todo código que el
            // agente proponga (para un objeto existente o uno que este mismo plan crea) se inserta
            // SIEMPRE comentado y atribuido a este agente; nunca reemplaza ni ejecuta código real.
            // EXCEPCIÓN: si el agente tiene commented: false en su front-matter, el código se
            // inserta ACTIVO. Las reglas de alcance igual corren sobre las acciones originales.
            if (agent.Commented)
            {
                actions = ConvertAgentActionsToCommentedSuggestions(agent, actions, out var scopeWarnings);
                if (actions.Count == 0)
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': nada para proponer sobre {objType}:{objName} (sin acciones de código, o ya había una sugerencia propia sin aplicar).");
                    if (!YaAvisadoSinNovedad(objType, objName, agent.Name))
                        PostAgentMessageCollapsed(agent, $"revisé {objType}:{objName} — sin novedad",
                            "Ya tenía una sugerencia mía sin aplicar, no la repito.");
                    return;
                }
            }
            else
            {
                // Para agentes commented: false, el scope check ChangesExistingLines es redundante:
                // el mismo pipeline ValidateAndCorrect (DryRun contra GeneXus + Sentinel) que se
                // ejecuta justo después ya valida el código propuesto con precisión real, detectando
                // errores de sintaxis, lógica y alcance con mensajes exactos de GeneXus.
                // La heurística ChangesExistingLines bloqueaba cualquier modificación de línea
                // (incluso las que el agente debe hacer) por diseño — incompatible con escritura activa.
            }

            // Segundo chequeo de dirty: la llamada al LLM puede tardar 30+ segundos — si el usuario
            // empezó a editar el objeto DURANTE ese lapso, la propuesta ya quedó basada en contenido
            // desactualizado. Mejor descartarla que mostrar un diff que choque con la edición en curso.
            if (IsObjectDirty(objName, objType))
            {
                Log.Info($"[GxBrain] Agente '{agent.Name}': {objType}:{objName} pasó a tener cambios sin grabar durante el análisis — se descarta la propuesta.");
                PostAgentMessageCollapsed(agent, $"{objType}:{objName} cambió mientras lo revisaba",
                    "Descarto esta propuesta para no chocar con tu edición en curso.");
                return;
            }

            PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Validando plan…");
            var vc = ValidateAndCorrect(actions, resp.Explanation);
            var planActions = vc.Item1;
            if (planActions == null || planActions.Count == 0)
            {
                Log.Info($"[GxBrain] Agente '{agent.Name}': el plan propuesto no pasó validación (DryRun/Sentinel) — se descarta.");
                PostAgentMessageCollapsed(agent, $"la propuesta para {objType}:{objName} no pasó la validación",
                    "Se descarta.");
                return;
            }

            // Si el plan validado es idéntico a uno ya aplicado con éxito por este agente
            // sobre este objeto, no hay nada nuevo que hacer — silencio total, sin mensaje.
            var planHash = ComputePlanHash(planActions);
            var hashKey = agent.Name + "::" + AgentKeyOf(objType, objName);
            if (!string.IsNullOrEmpty(planHash) && _agentAppliedPlanHashes.TryGetValue(hashKey, out var existing) && existing == planHash)
            {
                Log.Info($"[GxBrain] Agente '{agent.Name}': plan idéntico ya aplicado para {objType}:{objName} — sin cambios pendientes.");
                return;
            }

            // Los agentes NUNCA piden aprobación — ya tienen autorización por definición
            // (su .md existe y está ON). Todo cambio, estructural o de código, se aplica
            // directo y se documenta en la pestaña Documentation del objeto para trazabilidad.
            if (_execEngine == null)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': ExecutionEngine no disponible — no se pudo aplicar el plan en {objType}:{objName}.");
                return;
            }
            MarkAgentSelfApplied(agent.Name, objType, objName);
            PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Aplicando cambios…");
            var exec = _execEngine.Execute(_session, planActions);
            if (!exec.Success)
            {
                PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Error al aplicar");
                UnmarkAgentSelfApplied(agent.Name, objType, objName);
                Log.Warn($"[GxBrain] Agente '{agent.Name}': no se pudo aplicar el plan en {objType}:{objName}: {exec.Error}");
                PostAgentMessageCollapsed(agent, $"no se pudo aplicar el cambio en {objType}:{objName}",
                    exec.Error ?? "Error desconocido.");
                return;
            }
            // Guardar hash del plan aplicado: si el agente vuelve a dispararse sobre el mismo
            // objeto y propone el mismo plan, se saltea sin re-ejecutar ni mostrar mensaje.
            if (!string.IsNullOrEmpty(planHash))
            {
                _agentAppliedPlanHashes[hashKey] = planHash;
                Task.Run(() => SaveAgentAppliedHashes());
            }
            // Documentar en la pestaña Documentation del objeto
            WriteAgentDocumentation(agent, objName, objType, planActions, resp?.Explanation);
            PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Completado");
            TryOpenAffectedObjects(planActions);
            var structuralCount = planActions.Count(a => !AgentSafeAfterConversionTools.Contains(a?.Tool ?? string.Empty));
            var codeCount = planActions.Count(a => AgentSafeAfterConversionTools.Contains(a?.Tool ?? string.Empty));
            var summaryParts = new List<string>();
            if (structuralCount > 0) summaryParts.Add($"{structuralCount} cambio(s) estructural(es)");
            if (codeCount > 0) summaryParts.Add($"{codeCount} sugerencia(s) de código comentada(s)");
            PostAgentMessageCollapsed(agent, $"apliqué cambios en {objType}:{objName}: {string.Join(", ", summaryParts)}",
                (string.IsNullOrWhiteSpace(resp?.Explanation) ? "" : resp.Explanation));
            Log.Info($"[GxBrain] Agente '{agent.Name}': plan aplicado en {objType}:{objName} ({planActions.Count} acción(es), {structuralCount} estructural, {codeCount} código).");
        }

        // true si el plan ejecutado realmente cambió algo en la KB. Todas las tools de escritura
        // cuentan como "aplicaron algo" EXCEPTO suggest_code_hunks, que puede devolver éxito con
        // hunksApplied=0 (no-op: todos los hunks ya estaban propuestos por otra corrida). Si TODAS
        // las acciones del plan fueron suggest_code_hunks con hunksApplied=0, no se aplicó nada real.
        private static bool ExecResultAppliedSomething(ExecuteResult exec)
        {
            if (exec.ExecutedTools == null || exec.ExecutedTools.Count == 0) return false;
            for (int i = 0; i < exec.ExecutedTools.Count; i++)
            {
                if (!string.Equals(exec.ExecutedTools[i], "suggest_code_hunks", StringComparison.OrdinalIgnoreCase))
                    return true; // cualquier otra tool de escritura exitosa cuenta como cambio real

                var data = i < exec.ResultData?.Count ? exec.ResultData[i] : null;
                if (data == null) return true; // sin dato para verificar, asumir que aplicó (no bloquear el aviso)
                try
                {
                    var jObj = Newtonsoft.Json.Linq.JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(data));
                    var hunksAppliedToken = jObj["hunksApplied"];
                    var hunksApplied = hunksAppliedToken != null ? hunksAppliedToken.ToObject<int>() : -1;
                    if (hunksApplied != 0) return true; // -1 (campo ausente) o >0 = cuenta como cambio real
                }
                catch { return true; } // no se pudo parsear, no bloquear el aviso por las dudas
            }
            return false;
        }
    }
}
