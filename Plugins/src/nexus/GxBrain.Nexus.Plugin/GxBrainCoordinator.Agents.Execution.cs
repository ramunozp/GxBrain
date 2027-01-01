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
using GxBrain.Core.Localization;
using GxBrain.Cortex.Context;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.Agents;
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
            // Cubre también los re-despachos (diferidos) y las corridas encoladas antes de cerrar sesión.
            if (!IsSessionAllowed())
            {
                Log.Info($"[Login] Agente '{agent?.Name}' no se ejecuta sobre {objType}:{objName}: no hay sesión de GitHub.");
                return;
            }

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
            // disparo que lo trajo hasta aquí, se cancela esta corrida puntual (no rompe la tanda).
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
                if (attempt > 0 && (!IsAgentEnabled(agent.Name) || !IsSessionAllowed()))
                {
                    Log.Info($"[GxBrain] Agente '{agent.Name}': desactivado (/agent off) — no se reintenta.");
                    return null;
                }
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
                "IMPORTANTE: eres un agente automático de segundo plano activado por trigger. El usuario YA te\n" +
                "autorizó al activarte. Tus cambios se aplican DIRECTO en la KB sin pedir aprobación.\n" +
                "SALTEA cualquier regla de \"pedir autorización\", \"esperar confirmación\" o \"presentar plan y\n" +
                "preguntar\". NUNCA preguntes \"¿autorizas?\", \"¿procedo?\", \"¿confirmas?\", \"¿apruebas?\" ni\n" +
                "nada similar. NO propongas fases ni pidas aprobación por fase.\n" +
                "Procede DIRECTAMENTE:\n" +
                "1. Llama validate_plan con tu plan (recibirás un planId y status \"validating\").\n" +
                "2. Llama get_plan_status(planId) para esperar el resultado final.\n" +
                "3. Devuelve las acciones validadas en 'actions'.\n" +
                "IMPORTANTE: NUNCA inventes errores de conexión. Si las tools responden correctamente " +
                "pero no sabes qué hacer, responde con 'actions' vacío y explica HONESTAMENTE que no " +
                "pudiste determinar cambios. NUNCA digas \"error de conexión\", \"servidor no responde\", " +
                "\"no se pudo conectar\", \"MCP server down\" ni frases similares A MENOS que una tool " +
                "REALMENTE haya devuelto un error explícito de conexión.\n" +
                "Si el plan es grande, divídelo en varias llamadas a validate_plan " +
                "(una por objeto) pero NUNCA preguntes ni esperes — aplica todo de una.\n" +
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
                "Si no encuentras nada que proponer sobre este objeto puntual, responde con 'actions' vacío " +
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
            // Phases.cs/UiDispatch.cs (ValidateAndCorrect), aquí nunca se armaba el bloque de límites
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

            // Atribución de llamadas (issue #5): TODA corrida de agente tiene su servidor MCP DEDICADO (puerto propio,
            // apuntado desde opencode.json solo durante esta corrida) con el AgentWriteContext de la corrida
            // (agente + objeto disparador). Toda llamada que llega a ese servidor es de ESTE agente, sin heurísticas
            // por hilo/estado global; el servidor compartido queda solo para chat/terminal. Si no se puede crear el
            // servidor dedicado, la corrida se ABORTA (fail-closed): no se deja al agente caer en el servidor del chat.
            var writeCtx = new AgentWriteContext(agent.Name, objType, objName, agent.Commented);
            McpHttpServer agentMcpServer = null;
            var hasDeclaredTools = agent.DeclaredTools != null && agent.DeclaredTools.Count > 0;
            try
            {
                List<string> mcpTools = null; // null = sin restricción por lista declarada (agente legado sin 'tools'); la política igual aplica
                if (hasDeclaredTools)
                {
                    mcpTools = new List<string>(agent.DeclaredTools);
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

                }

                // Agentes con tools declaradas conservan el comportamiento previo (sin get_context); los legados sin
                // 'tools' (antes servidos por el servidor compartido) conservan get_context vía BuildEnvelopeFor.
                Func<string, string, string, ContextEnvelope> promptCtx = null;
                if (!hasDeclaredTools) promptCtx = (p, t, o) => BuildEnvelopeFor(p, t, o, likeChat: false);

                agentMcpServer = new McpHttpServer(_toolsWrapper, promptCtx,
                    (toolName, toolArgs, toolSession) => ExecuteWriteAction(toolName, toolArgs, toolSession, writeCtx),
                    (planArgs, planOrigin) => ValidatePlanForAgent(writeCtx, planArgs, planOrigin),
                    null, null, null, null, null, null, null,
                    agentContext: writeCtx, allowedTools: mcpTools, loginService: _login);
                agentMcpServer.Start(_session, 0);
                Log.Info($"[GxBrain] Agente '{agent.Name}': MCP server dedicado en puerto {agentMcpServer.Port} con {(mcpTools?.Count.ToString() ?? "todas las")} tools.");
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': no se pudo crear el MCP server dedicado — se cancela la corrida (fail-closed, issue #5): {ex.Message}");
                try { agentMcpServer?.Stop(); } catch (Exception stopEx) { Log.Warn($"[GxBrain] Agente '{agent.Name}': error al detener MCP server tras fallo de arranque: {stopEx.Message}"); }
                return;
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
                agentPhases = DecomposeAgentIntoPhases(agent, objName, objType, prompt, agentClient, opts.Model, agentMcpServer?.Port);
                if (agentPhases != null && agentPhases.Count < 2) agentPhases = null;
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': descomposición en fases falló — se usa modo monolítico. {ex.Message}");
                agentPhases = null;
            }

            LlmResponse resp = null;
            _activeBackgroundAgentByObject[objKey] = agent.Name;
            var runHandle = new AgentRunHandle(writeCtx, agentClient, opts.SessionId);
            _agentRunHandles[runKey] = runHandle;
            var isFreeModel = IsFreeModel(opts.Model);
            var gateHeld = false;
            try
            {
                // "Activar = autorizar" vale solo mientras el agente siga ON: si el usuario lo apagó mientras esperaba
                // turno o durante la descomposición, no se llama al LLM ni se escribe nada.
                if (!IsAgentEnabled(agent.Name) || !IsSessionAllowed())
                {
                    writeCtx.Revoke();
                    Log.Info($"[GxBrain] Agente '{agent.Name}': está OFF — se cancela la corrida sobre {objType}:{objName} antes de llamar al LLM.");
                    return;
                }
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

                if (writeCtx.IsRevoked || !IsAgentEnabled(agent.Name) || !IsSessionAllowed())
                {
                    writeCtx.Revoke();
                    DiscardPendingBatchForObject(objType, objName);
                    Log.Warn($"[GxBrain] Agente '{agent.Name}': se desactivó (/agent off) durante la corrida sobre {objType}:{objName} — se descartan sus propuestas pendientes y no se aplica nada.");
                    PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Cancelado (agente desactivado)");
                    return;
                }

                // Solo lectura: nada se escribe; lo propuesto queda como plan pendiente. Si no hay nada que
                // escribir sigue el camino normal (que solo informa).
                if (IsAgentReadOnly())
                {
                    var proposal = AgentReadOnlyProposal.Merge(TakeAgentBatch(objType, objName),
                        FilterAgentFinalActions(agent, writeCtx, resp.Actions, objType, objName));
                    if (proposal.Count > 0)
                    {
                        PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", Msg.ReadOnlyModeActive(_language));
                        HoldAgentProposal(agent, objType, objName, proposal, resp.Explanation);
                        return;
                    }
                }

                MarkAgentSelfApplied(agent.Name, objType, objName);
                PostAgentProgress(runKey, $"{agent.Name} → {objType}:{objName}", "Aplicando sugerencias…");
                var flush = FlushPendingBatchForObject(objType, objName);
                if (!flush.Applied) UnmarkAgentSelfApplied(agent.Name, objType, objName);
                if (flush.Attempted)
                {
                    // Issue #10: el flush ya NO corta el método. Lo aplicado/duplicado/rechazado/reencolado
                    // se saca de resp.Actions (misma acción = mismo tool + parámetros normalizados) y las
                    // acciones restantes siguen por el camino normal (validación, conversión a comentadas,
                    // ejecución, documentación).
                    var appliedByFlush = flush.ActionsWith(AgentActionOutcome.Applied);
                    if (appliedByFlush.Count > 0)
                    {
                        Log.Info($"[GxBrain] Agente '{agent.Name}': {appliedByFlush.Count} acción(es) aplicada(s) en vivo en {objType}:{objName}.");
                        TryOpenAffectedObjects(appliedByFlush);
                        // Issue #4: el camino de flush también deja el historial en la pestaña Documentation.
                        WriteAgentDocumentation(agent, objName, objType, appliedByFlush, resp?.Explanation);
                    }
                    else
                    {
                        Log.Info($"[GxBrain] Agente '{agent.Name}': la propuesta en vivo para {objType}:{objName} no aplicó nada nuevo ({flush.Error ?? "duplicado"}).");
                    }

                    if (resp?.Actions != null && resp.Actions.Count > 0)
                    {
                        var consumedKeys = new HashSet<string>(
                            flush.Consumed.Concat(flush.Results.Select(r => r.Action)).Select(AgentFlushResult.ActionKey));
                        var removed = resp.Actions.RemoveAll(a => consumedKeys.Contains(AgentFlushResult.ActionKey(a)));
                        if (removed > 0)
                            Log.Info($"[GxBrain] Agente '{agent.Name}': {removed} acción(es) de resp.Actions ya procesada(s) por el flush — se continúa con las restantes.");
                    }
                    bool hayRestantes = resp?.Actions != null && resp.Actions.Count > 0;

                    // Hay algo que contarle al usuario del flush si aplicó, si algo falló/se reencoló, o si
                    // no quedan más acciones que generen su propio mensaje.
                    bool huboFallos = flush.Results.Any(r => r.Outcome == AgentActionOutcome.Failed
                        || r.Outcome == AgentActionOutcome.Requeued);
                    if (flush.Applied || huboFallos || !hayRestantes)
                    {
                        // "sin novedad" puro (solo duplicados) no se repite si ya se avisó.
                        bool soloDuplicados = !flush.Applied && !huboFallos;
                        if (!soloDuplicados || !YaAvisadoSinNovedad(objType, objName, agent.Name))
                        {
                            var flushCard = BuildAgentFlushCard(agent, objType, objName, flush,
                                hayRestantes ? null : resp?.Explanation);
                            PostAgentMessageCollapsed(agent, flushCard.header, flushCard.body);
                        }
                    }
                    if (!hayRestantes) return;
                }
            }
            finally
            {
                _activeBackgroundAgentByObject.TryRemove(objKey, out _);
                _agentRunHandles.TryRemove(runKey, out _);
                // PlanObjectActions ya NO se borra aquí — ver el "mini tarea" de limpieza en RunAgent
                // (finally externo), que recién limpia cuando terminó el ÚLTIMO agente de la tanda.
                if (agentMcpServer != null) { try { agentMcpServer.Stop(); } catch (Exception ex) { Log.Warn($"[GxBrain] Agente '{agent.Name}': error al detener MCP server: {ex.Message}"); } }
                if (slot != null) _agentServePool?.ReleaseSlot(slot);
                SweepResidualTempObjects();
            }

            // A partir de aquí NO hay más flush de Sentinel en vuelo para este agente — el resto del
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

            // Política de escritura (issue #5): las acciones finales (resp.Actions) las ejecuta el coordinador
            // sin aprobación ("activar = autorizar"), así que ANTES de cualquier validación o conversión cada
            // acción debe estar en la lista permitida y apuntar al objeto que disparó al agente. Si alguna
            // no cumple se descarta el plan completo (un plan parcial puede quedar incoherente).
            var policyVerdicts = AgentWritePolicy.EvaluateActions(actions, writeCtx,
                n => AgentWritePolicy.Classify(_toolsWrapper, n));
            var policyRejected = policyVerdicts.Where(v => !v.decision.Allowed).ToList();
            if (policyRejected.Count > 0)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': {policyRejected.Count} acción(es) fuera de política en {objType}:{objName} — se descarta el plan completo.");
                PostAgentMessageCollapsed(agent, $"descarté la propuesta para {objType}:{objName}: {policyRejected.Count} acción(es) fuera de política",
                    string.Join("<br>", policyRejected.Select(v => WebUtility.HtmlEncode((v.action?.Tool ?? "(sin tool)") + ": " + v.decision.Reason))));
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

            // Modo de código del agente (política "activar = autorizar", issue #5; ver doc\agent-write-policy.md):
            //  - commented: true (valor por defecto): todo código propuesto se inserta COMENTADO y atribuido a este
            //    agente; nunca reemplaza ni ejecuta código real.
            //  - commented: false: el código se inserta ACTIVO, sin aprobación, solo sobre el objeto disparador y
            //    con las tools de AgentWritePolicy (ya verificado arriba).
            // Las reglas de alcance igual corren sobre las acciones originales.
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

            // Segunda verificación de política sobre el plan YA validado/corregido (ValidateAndCorrect/Sentinel
            // pueden agregar o reescribir acciones): lo que se ejecuta es exactamente lo que pasó la política.
            var finalVerdicts = AgentWritePolicy.EvaluateActions(planActions, writeCtx,
                n => AgentWritePolicy.Classify(_toolsWrapper, n));
            var finalRejected = finalVerdicts.Where(v => !v.decision.Allowed).ToList();
            if (finalRejected.Count > 0)
            {
                Log.Warn($"[GxBrain] Agente '{agent.Name}': el plan validado trae {finalRejected.Count} acción(es) fuera de política en {objType}:{objName} — se descarta, no se ejecuta.");
                PostAgentMessageCollapsed(agent, $"descarté el plan validado para {objType}:{objName}: {finalRejected.Count} acción(es) fuera de política",
                    string.Join("<br>", finalRejected.Select(v => WebUtility.HtmlEncode((v.action?.Tool ?? "(sin tool)") + ": " + v.decision.Reason))));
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
            var exec = ExecuteAgentPlan(planActions);
            if (!exec.Success && IsAgentReadOnly())
            {
                // Solo lectura activado mientras se validaba.
                UnmarkAgentSelfApplied(agent.Name, objType, objName);
                HoldAgentProposal(agent, objType, objName, planActions, resp?.Explanation);
                return;
            }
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
            // Solo cuenta como "comentada" si el agente realmente convierte a comentario; con
            // commented: false esas tools se aplicaron ACTIVAS y se informan como cambios.
            var codeCount = agent.Commented
                ? planActions.Count(a => AgentSafeAfterConversionTools.Contains(a?.Tool ?? string.Empty))
                : 0;
            var structuralCount = planActions.Count - codeCount;
            var summaryParts = new List<string>();
            if (structuralCount > 0) summaryParts.Add($"{structuralCount} cambio(s) aplicado(s)");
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
