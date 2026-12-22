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
        // ── /agent new <descripción>: generación directa con LLM ─────────────────────────

        // Catálogo REAL de tools para el wizard — en vivo, desde ToolRegistry (la misma fuente que usa
        // BuildToolLists para chat/terminal). Nunca una lista fija en el prompt: agregar/sacar una tool
        // del registro se refleja aquí solo, sin tocar este método. Cada línea trae nombre con prefijo
        // gxbrain_ (la convención que usa el campo tools: del YAML), si es lectura o escritura, a qué
        // tipos de objeto aplica, y su descripción real — así el modelo elige con criterio, no adivina.
        private string BuildAgentWizardToolCatalog()
        {
            try
            {
                var sb = new StringBuilder();

                // Tools "sintéticas" del pipeline de escritura (McpHttpServer.BuildToolList): no viven
                // en ToolRegistry porque no son IKbTool — son el mecanismo fijo de contexto+validación+
                // aplicación que usa TODO agente que escriba. No son una lista adivinada: son las 4
                // piezas estructurales del pipeline, documentadas donde se definen de verdad.
                sb.AppendLine("- gxbrain_get_context (lectura; aplica a: todos los tipos): primer paso obligatorio antes de crear o modificar — trae el contexto real del objeto (RAG + skills + estado actual).");
                sb.AppendLine("- gxbrain_validate_plan (escritura; aplica a: todos los tipos): valida y corrige el plan contra GeneXus (DryRun + Sentinel) ANTES de aplicar. Obligatoria para cualquier agente que proponga cambios.");
                sb.AppendLine("- gxbrain_get_plan_status (lectura; aplica a: todos los tipos): consulta el resultado de un validate_plan asíncrono — siempre va junto con validate_plan.");
                sb.AppendLine("- gxbrain_apply_plan (escritura; aplica a: todos los tipos): aplica un plan ya validado. Obligatoria para cualquier agente con commented: false que deba aplicar sus propios cambios.");

                var reg = new ToolRegistry(_recycleBin, _memory);
                var all = reg.GetAll();
                foreach (var t in all.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                {
                    var kind = t.IsReadOnly ? "lectura" : "escritura";
                    var types = (t.ApplicableTypes == null || t.ApplicableTypes.Count == 0)
                        ? "todos los tipos" : string.Join(", ", t.ApplicableTypes);
                    sb.AppendLine($"- gxbrain_{t.Name} ({kind}; aplica a: {types}): {t.Description}");
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBrain] BuildAgentWizardToolCatalog falló: " + ex.Message);
                return null;
            }
        }

        // Modo single-turn: el usuario ya describió todo en el mensaje, el LLM genera el .md.
        private string HandleAgentWizardDirect(string description, string scope = "kb")
        {
            if (_llmClient == null)
                return "Motor LLM no disponible — no se puede generar el agente en este momento.";

            // Recarga bajo demanda (mismo patrón que HandleAgentToggleCommand): el .md de un agente
            // pudo borrarse/crearse desde el último reescaneo — sin esto, el wizard le ofrece al LLM
            // como "existente" un agente que ya no está en disco, y el nuevo agente termina con un
            // depends_on roto apuntando a nada.
            try { _agentLoader = new AgentLoader(ComputeKnowledgePath(), GxBrainDir()); }
            catch (Exception ex) { Log.Warn("[GxBrain] HandleAgentWizardDirect (reload AgentLoader): " + ex.Message); }

            var wizardModel = string.IsNullOrWhiteSpace(_agentModel) ? _model : _agentModel;

            // Recolectar contexto: agentes ya existentes y sus dependencias
            var sb = new StringBuilder();
            if (_agentLoader != null && _agentLoader.All.Count > 0)
            {
                sb.AppendLine("Agentes YA existentes (puedes declarar dependencia con depends_on):");
                foreach (var a in _agentLoader.All)
                {
                    var deps = a.DependsOn != null && a.DependsOn.Count > 0
                        ? " (depende de: " + string.Join(", ", a.DependsOn) + ")"
                        : "";
                    sb.AppendLine($"  - {a.Name} [{a.Trigger}]{deps}");
                }
            }
            else
            {
                sb.AppendLine("No hay agentes existentes todavía — el nuevo agente no necesita depends_on.");
            }
            var existingAgentsCtx = sb.ToString();

            // Pedido explícito del usuario (2026-07-29, causa raíz verificada leyendo el código):
            // el prompt del wizard AFIRMABA "las herramientas gxbrain_* en tu contexto son solo de
            // referencia" pero nunca se armaba ni se mandaba ningún catálogo — el modelo elegía
            // nombres de tools de memoria, sin nada real delante, así que agentes generados quedaban
            // sin la herramienta que su propia tarea necesitaba (bug real reproducido: un agente que
            // debía "inferir a qué tabla pertenece un atributo" nunca tuvo una tool capaz de
            // responder eso). Se arma aquí el catálogo REAL, en vivo, desde el mismo ToolRegistry que
            // usa todo el resto del plugin (chat, terminal, agentes) — nunca una lista fija en el
            // prompt: si mañana se agrega o saca una tool del registro, esto se actualiza solo.
            var toolCatalogCtx = BuildAgentWizardToolCatalog();

            // Mismo criterio para el RAG (bug real reproducido antes, 2026-07-29): el wizard nunca
            // consultaba el RAG (a diferencia del chat normal y de la corrida real de un agente ya
            // creado, que sí usan DynamicContext), por eso inventaba sintaxis de reglas que no existe
            // (ej. NoAccept con un mensaje entre comillas) pese a estar documentada correctamente en
            // el RAG. Se trae aquí el mismo mecanismo de "RAG por mención" (KnowledgeLoader.
            // GetMentionedRag) que ya usa Sentinel, filtrando por las palabras de la descripción.
            string wizardRagCtx = null;
            try
            {
                var wizardKnowledge = new KnowledgeLoader(ComputeKnowledgePath(), GxBrainDir());
                wizardRagCtx = wizardKnowledge.GetMentionedRag(description, excludeType: null);
            }
            catch (Exception ex) { Log.Warn("[GxBrain] HandleAgentWizardDirect: GetMentionedRag falló: " + ex.Message); }

            var wizardPrompt =
                "[DIRECTIVA INTERNA — NO RESPONDAS A ESTO, NO ES PARTE DEL MENSAJE AL USUARIO]\n" +
                "IMPORTANTE: esto es un GENERADOR DE ARCHIVOS, no un asistente de chat. NO es una conversación con un\n" +
                "usuario. NO propongas fases. NO preguntes nada. NO pidas aprobación. NO confirmes.\n" +
                "Más abajo tienes, bajo '## Herramientas gxbrain_* disponibles', el catálogo REAL y COMPLETO\n" +
                "de las tools existentes — es la ÚNICA fuente válida de nombres. Están ahí SOLO DE\n" +
                "REFERENCIA: para que conozcas los nombres reales y elijas los correctos para el campo\n" +
                "tools: del YAML — NUNCA inventes un nombre que no esté en esa lista.\n" +
                "NO las invoques — no son para ejecutar, son para COPIAR SUS NOMBRES EXACTOS al archivo .md.\n" +
                "Tu ÚNICA tarea es generar el texto de un archivo .md con front-matter YAML.\n" +
                "Responde ÚNICAMENTE con el contenido del archivo .md, sin markdown fences, sin texto antes ni después.\n" +
                "[/DIRECTIVA INTERNA]\n\n" +
                LanguageDirective(_language) + "\n\n" +
                "Genera la definición de un agente GxBrain en formato Markdown con front-matter YAML.\n\n" +
                "Estructura OBLIGATORIA:\n" +
                "---\n" +
                "name: nombre-del-agente (breve, sin espacios, guiones para separar palabras)\n" +
                "trigger: on_open | on_create | on_modify | on_manual (elige el que mejor encaje)\n" +
                "objectTypes: [Transaction, Procedure, WebPanel, Panel, SDT, Table] (solo los relevantes)\n" +
                "tools: [gxbrain_get_transaction_attributes, gxbrain_validate_plan] (nombres EXACTOS de las\n" +
                "  tools gxbrain_* que el agente necesita. NUNCA uses [read] ni [read, write].)\n" +
                "commented: true | false (true = código comentado, false = código activo. SIEMPRE incluir este campo)\n" +
                "depends_on: [otro-agente] (opcional — solo si NECESITA que otro agente corra antes)\n" +
                "---\n\n" +
                "Instrucciones claras y concretas (texto libre después del segundo ---).\n" +
                "Usa lenguaje imperativo: \"revisa\", \"verifica\", \"agrega\", \"propone\".\n" +
                "Estructura en pasos numerados si son varios. Especifica QUÉ revisar, CÓMO actuar y CUÁNDO no actuar.\n\n" +
                "REGLAS:\n" +
                "- El nombre DEBE ser corto, descriptivo y sin espacios (guiones para separar).\n" +
                "- Elige el trigger más natural: on_create para objetos nuevos, on_modify para cambios, on_open para revisión.\n" +
                "- objectTypes: solo los tipos donde aplica. Vacío = todos los tipos (casi nunca quieres esto).\n" +
                "- tools: usa SOLO nombres de las herramientas gxbrain_* visibles en tu contexto.\n" +
                "  Copia los nombres EXACTOS tal como aparecen (ej: gxbrain_get_source_part).\n" +
                "  NUNCA uses [read] ni [read, write] — esos formatos son obsoletos.\n" +
                "  Las tools van EXCLUSIVAMENTE en el YAML, JAMÁS en el cuerpo.\n" +
                "- depends_on: SOLO si este agente necesita que otro corra antes. Si no, omite el campo.\n" +
                "- Las instrucciones (cuerpo) deben decir QUÉ hacer y EN QUÉ ORDEN, en lenguaje natural.\n" +
                "  NO menciones tools en el cuerpo — el usuario no las conoce. Las tools van solo en el YAML.\n" +
                "- Si el agente crea objetos o atributos, DEBE verificar primero si ya existen.\n" +
                "- NO uses nombres de objetos hardcodeados (ej. \"AuditoriaSeguridad\") a menos que sea parte del diseño.\n" +
                "- Si abajo hay una sección '## RAG relevante', esa es la ÚNICA fuente válida para sintaxis de\n" +
                "  GeneXus (reglas, eventos, etc.) — úsala tal cual, NUNCA inventes una sintaxis distinta.\n" +
                "- COHERENCIA instrucciones↔tools (bug real reproducido 2026-07-29): si el cuerpo le pide al\n" +
                "  agente 'averiguar', 'inferir', 'determinar' o 'buscar' algo sobre la KB (ej. a qué tabla\n" +
                "  pertenece un atributo, qué nivel tiene una transacción, qué propiedades tiene un objeto),\n" +
                "  el campo tools: DEBE incluir una herramienta capaz de responder ESA pregunta puntual —\n" +
                "  gxbrain_get_source_part SOLO sirve para código fuente (Procedure/DataProvider/Report/\n" +
                "  MasterPage/BC/DataView), NUNCA para inspeccionar un Attribute u otro objeto sin código.\n" +
                "  Para dudas sobre atributos/tablas/propiedades usa gxbrain_get_object_properties,\n" +
                "  gxbrain_get_transaction_attributes o gxbrain_search_kb_objects, según corresponda. Si\n" +
                "  ninguna tool disponible puede resolver esa pregunta, NO le pidas esa inferencia al agente\n" +
                "  — reescribe las instrucciones para que actúe solo con lo que sí puede consultar.\n\n" +
                existingAgentsCtx + "\n" +
                "## Herramientas gxbrain_* disponibles (catálogo real, único válido para el campo tools:)\n" +
                (string.IsNullOrWhiteSpace(toolCatalogCtx) ? "(no se pudo cargar el catálogo — no declares tools inventadas, deja la lista vacía)\n\n" : toolCatalogCtx + "\n") +
                (string.IsNullOrWhiteSpace(wizardRagCtx) ? "" : "## RAG relevante (fuente real, no inventes otra sintaxis)\n" + wizardRagCtx + "\n\n") +
                "Descripción del usuario:\n" + description;

            try
            {
                var opts = new LlmRunOptions
                {
                    SessionId = (_chatSessionId ?? _session.SessionId) + "::agent-wizard::" + Guid.NewGuid().ToString("N"),
                    AgentType = "wizard",
                    Model = wizardModel,
                    Purpose = "agent-wizard",
                    TimeoutSeconds = 120,
                    StaticContext = "## GENERADOR DE AGENTES (no es un chat)\n" +
                        LanguageDirective(_language) + "\n" +
                        "Eres un generador de definiciones de agentes GxBrain. Tu única tarea es producir\n" +
                        "el texto de un archivo .md con front-matter YAML.\n" +
                        "- Las herramientas gxbrain_* en tu contexto son SOLO DE REFERENCIA: úsalas para elegir\n" +
                        "  los nombres correctos en el campo tools: del YAML. NO las invoques — no las ejecutes.\n" +
                        "- NO inspecciones la KB. NO busques objetos.\n" +
                        "- NO propongas fases. NO dividas en pasos fuera del archivo.\n" +
                        "- NO pidas aprobación. NO preguntes nada. NO confirmes.\n" +
                        "- Responde ÚNICAMENTE con el contenido del archivo .md, sin texto antes ni después, sin markdown fences.\n"
                };

                // Reintento con feedback puntual (bug real reproducido 2026-07-29, modelo
                // deepseek-v4-flash-free): el LLM a veces omite el "---" de cierre del front-matter
                // o deja 'name' vacío/inválido. El parser ya tolera el cierre faltante (AgentLoader.
                // ParseAgent), pero si igual no se puede rescatar un 'name' válido, se reintenta UNA
                // vez señalando el error concreto antes de rendirse.
                const int maxAttempts = 2;
                LlmResponse resp = null;
                string generatedMd = null;
                AgentDefinition parsedCheck = null;
                string agentName = null;

                for (int attempt = 1; attempt <= maxAttempts; attempt++)
                {
                    var promptForAttempt = wizardPrompt;
                    if (attempt > 1)
                    {
                        promptForAttempt += "\n\nATENCIÓN: tu respuesta anterior no se pudo interpretar " +
                            "(front-matter incompleto o campo 'name' vacío/inválido). Repite la generación " +
                            "asegurándote de incluir el '---' de CIERRE del front-matter antes del cuerpo, " +
                            "y un campo 'name' no vacío.";
                    }

                    opts.SessionId = (_chatSessionId ?? _session.SessionId) + "::agent-wizard::" + Guid.NewGuid().ToString("N");
                    _chatTurnActive = true;
                    try { resp = _llmClient.Run(opts, promptForAttempt); }
                    finally { _chatTurnActive = false; }

                    generatedMd = (resp?.Explanation ?? "").Trim();
                    if (string.IsNullOrEmpty(generatedMd) || generatedMd.Length < 30)
                    {
                        if (attempt == maxAttempts)
                            return "El LLM no generó una definición válida tras reintentar. Intenta de nuevo con una descripción más detallada.";
                        continue;
                    }

                    // Re-parsear con el MISMO parser que usa AgentLoader en producción (no una extracción
                    // manual aparte) — bug real reproducido (2026-07-29): el LLM generó 'tools:' en YAML
                    // multilínea con guiones en vez del formato inline pedido en el prompt; una extracción
                    // manual como la de antes solo miraba 'name' y no detectaba que 'tools'/'trigger'
                    // habían quedado mal formados, así que el .md se grababa igual, se marcaba con
                    // "# @gxbrain" (lo que además apaga ValidateAgentTools, la única red de seguridad que
                    // podía haberlo corregido después) y el agente quedaba INVALID para siempre sin que
                    // nadie se enterara. Re-parsear aquí con la función real, ANTES de grabar y marcar,
                    // detecta el problema en el momento y evita persistir un agente roto.
                    parsedCheck = AgentLoader.ParseAgent(generatedMd, "<wizard>");
                    agentName = parsedCheck?.Name;

                    if (!string.IsNullOrWhiteSpace(agentName)) break;

                    if (attempt == maxAttempts)
                        return "El LLM generó una definición sin nombre de agente válido tras reintentar. Intenta de nuevo.<br><br>Contenido generado:<br><pre>" +
                            WebUtility.HtmlEncode(generatedMd.Substring(0, Math.Min(generatedMd.Length, 500))) + "</pre>";
                }

                if (parsedCheck.Trigger == AgentTrigger.Unknown)
                    return "El LLM generó un 'trigger' no reconocido (debe ser on_open, on_create, on_modify u on_manual). Intenta de nuevo.<br><br>Contenido generado:<br><pre>" +
                        WebUtility.HtmlEncode(generatedMd.Substring(0, Math.Min(generatedMd.Length, 500))) + "</pre>";

                if (!parsedCheck.CanRead && !parsedCheck.CanWrite &&
                    (parsedCheck.DeclaredTools == null || parsedCheck.DeclaredTools.Count == 0))
                    return "El LLM generó el campo 'tools' vacío o en un formato que no se pudo interpretar " +
                        "(debe ser <code>tools: [gxbrain_x, gxbrain_y]</code> en una sola línea, o una lista YAML " +
                        "con guiones). El agente quedaría sin ninguna herramienta y no podría hacer nada. " +
                        "Intenta de nuevo.<br><br>Contenido generado:<br><pre>" +
                        WebUtility.HtmlEncode(generatedMd.Substring(0, Math.Min(generatedMd.Length, 500))) + "</pre>";

                // Pedido explícito del usuario (2026-07-29): algunas tools son estructurales para
                // CUALQUIER agente — no quedan a criterio del LLM aunque el prompt ya se lo pida (eso
                // es best-effort, esto es garantía). get_context es el primer paso obligatorio de
                // cualquier agente (lectura); validate_plan/get_plan_status/apply_plan son el pipeline
                // fijo de escritura — si el agente ya puede escribir (CanWrite, detectado por
                // AgentLoader a partir de las tools que el LLM sí declaró), se agregan las tres.
                parsedCheck.DeclaredTools = parsedCheck.DeclaredTools ?? new List<string>();
                if (!parsedCheck.DeclaredTools.Any(t => string.Equals(t, "gxbrain_get_context", StringComparison.OrdinalIgnoreCase)))
                    parsedCheck.DeclaredTools.Add("gxbrain_get_context");
                if (parsedCheck.CanWrite)
                {
                    foreach (var required in new[] { "gxbrain_validate_plan", "gxbrain_get_plan_status", "gxbrain_apply_plan" })
                        if (!parsedCheck.DeclaredTools.Any(t => string.Equals(t, required, StringComparison.OrdinalIgnoreCase)))
                            parsedCheck.DeclaredTools.Add(required);
                }
                parsedCheck.CanRead = true;

                // Guardar en la carpeta agents/ de la KB o del plugin según el alcance elegido.
                bool isGlobal = string.Equals(scope, "global", StringComparison.OrdinalIgnoreCase);
                string agentsDir;
                string knowledgePath = null;
                if (isGlobal)
                {
                    knowledgePath = ComputeKnowledgePath();
                    agentsDir = Path.Combine(knowledgePath, "agents");
                }
                else
                {
                    var gxBrainDir = GxBrainDir();
                    if (string.IsNullOrEmpty(gxBrainDir))
                        return "No se pudo determinar la carpeta de GxBrain para esta KB.";
                    agentsDir = Path.Combine(gxBrainDir, "agents");
                }
                Directory.CreateDirectory(agentsDir);

                var safeFileName = agentName.Replace(" ", "-").ToLowerInvariant();
                // Sanitizar nombre de archivo
                foreach (var c in Path.GetInvalidFileNameChars())
                    safeFileName = safeFileName.Replace(c.ToString(), "");
                var filePath = Path.Combine(agentsDir, safeFileName + ".md");

                // Si ya existe, no sobreescribir — agregar sufijo numérico
                if (File.Exists(filePath))
                {
                    int suffix = 1;
                    string baseName = safeFileName;
                    while (File.Exists(filePath))
                    {
                        safeFileName = baseName + "-" + suffix;
                        filePath = Path.Combine(agentsDir, safeFileName + ".md");
                        suffix++;
                    }
                }

                // Pedido explícito del usuario (2026-07-29): no confiar en que el LLM haya respetado
                // el formato inline 'tools: [a, b, c]' pedido en el prompt — reproducido en vivo, el
                // LLM volvió a generar YAML multilínea con guiones pese a la instrucción explícita.
                // Ya no rompe el parseo (fix del formato multilínea en AgentLoader), pero seguía sin
                // ser el formato pedido. En vez de perseguir el cumplimiento del LLM, se reconstruye
                // el front-matter en formato canónico a partir de 'parsedCheck' (lo que YA se parseó
                // y validó arriba) — determinístico, no depende de cómo el LLM decida escribirlo.
                var normalizedMd = BuildNormalizedAgentMarkdown(parsedCheck);
                File.WriteAllText(filePath, normalizedMd + "\n\n# @gxbrain\n", new UTF8Encoding(false));

                // Recargar AgentLoader para que el nuevo agente esté disponible inmediatamente
                try { _agentLoader = new AgentLoader(ComputeKnowledgePath(), GxBrainDir()); }
                catch (Exception ex) { Log.Warn("[GxBrain] HandleAgentWizard (reload AgentLoader): " + ex.Message); }

                PruneStaleAgentEnabledKeys(_agentLoader?.All);

                Log.Info($"[GxBrain] Agente '{agentName}' creado vía wizard en '{filePath}' (alcance: {scope}).");
                // Pedido explícito del usuario (2026-07-29): mostrar /agent list automáticamente al
                // terminar /agent new (en sus dos variantes — directa y wizard paso a paso, ambas
                // pasan por este único punto de éxito), para confirmar en el momento si el agente
                // recién creado quedó ON/OFF/INVALID sin que el usuario tenga que pedirlo aparte.
                return $"Agente <b>{WebUtility.HtmlEncode(agentName)}</b> creado correctamente.<br>" +
                    $"Alcance: <b>{WebUtility.HtmlEncode(isGlobal ? "global (todas las KB)" : "esta KB")}</b><br>" +
                    $"Archivo: <code>{WebUtility.HtmlEncode(safeFileName + ".md")}</code><br>" +
                    $"Edita el .md a mano si necesitas ajustar algo.<br><br>" +
                    BuildAgentListHtml(_agentLoader?.All ?? new List<AgentDefinition>());
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] HandleAgentWizardDirect falló.", ex);
                return "Error al generar el agente: " + ex.Message;
            }
        }

        // Reconstruye el .md de un agente en formato canónico (front-matter con listas SIEMPRE
        // inline '[a, b, c]') a partir de una AgentDefinition ya parseada — usado por
        // HandleAgentWizardDirect para no depender de que el LLM haya respetado el formato pedido
        // en el prompt. 'agent.Instructions' ya viene sin el front-matter (extraído por ParseAgent).
        private static string BuildNormalizedAgentMarkdown(AgentDefinition agent)
        {
            var sb = new StringBuilder();
            sb.Append("---\n");
            sb.Append("name: ").Append(agent.Name).Append('\n');
            sb.Append("trigger: ").Append(TriggerToYaml(agent.Trigger)).Append('\n');
            sb.Append("objectTypes: [").Append(string.Join(", ", agent.ObjectTypes ?? new List<string>())).Append("]\n");
            sb.Append("tools: [").Append(string.Join(", ", ToolsYamlItems(agent))).Append("]\n");
            sb.Append("commented: ").Append(agent.Commented ? "true" : "false").Append('\n');
            if (agent.DependsOn != null && agent.DependsOn.Count > 0)
                sb.Append("depends_on: [").Append(string.Join(", ", agent.DependsOn)).Append("]\n");
            sb.Append("---\n\n");
            sb.Append(agent.Instructions ?? "");
            return sb.ToString();
        }

        private static string TriggerToYaml(AgentTrigger trigger)
        {
            switch (trigger)
            {
                case AgentTrigger.OnOpen: return "on_open";
                case AgentTrigger.OnCreate: return "on_create";
                case AgentTrigger.OnModify: return "on_modify";
                case AgentTrigger.OnManual: return "on_manual";
                // No debería llegar aquí — HandleAgentWizardDirect ya rechaza Trigger == Unknown
                // antes de llamar a este método.
                default: return "on_manual";
            }
        }

        // Nombres concretos de tools si los hay (caso normal); si no, el formato legado
        // [read]/[write]/[read, write] derivado de CanRead/CanWrite (caso que el usuario haya
        // escrito literalmente 'read'/'write' en vez de tools gxbrain_* concretas).
        private static List<string> ToolsYamlItems(AgentDefinition agent)
        {
            if (agent.DeclaredTools != null && agent.DeclaredTools.Count > 0)
                return agent.DeclaredTools;

            var legacy = new List<string>();
            if (agent.CanRead) legacy.Add("read");
            if (agent.CanWrite) legacy.Add("write");
            return legacy;
        }

        private void ValidateAgentTools(AgentDefinition agent)
        {
            if (agent.HasGxBrainMarker || agent.DeclaredTools == null || agent.DeclaredTools.Count > 0) return;
            if (!IsSessionAllowed()) { Log.Warn($"[Login] ValidateAgentTools de '{agent.Name}' bloqueado: no hay sesión de GitHub."); return; }
            if (_llmClient == null) { Log.Warn($"[GxBrain] ValidateAgentTools: _llmClient no disponible para '{agent.Name}'."); return; }

            var sourcePath = agent.SourcePath;
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                Log.Warn($"[GxBrain] ValidateAgentTools: '{agent.Name}' no tiene SourcePath válido ('{sourcePath}').");
                return;
            }

            Log.Info($"[GxBrain] ValidateAgentTools: '{agent.Name}' no declara tools concretas — pidiendo al LLM que las determine.");
            var body = File.ReadAllText(sourcePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(body)) return;

            try
            {
                var rewritePrompt = "[DIRECTIVA INTERNA — NO RESPONDAS A ESTO, NO ES PARTE DEL MENSAJE AL USUARIO]\n" +
                    "IMPORTANTE: eres un reescritor de archivos de agente GxBrain. NO llames herramientas MCP.\n" +
                    "NO preguntes. NO pidas aprobación. Tu ÚNICA tarea es reescribir el archivo que te paso,\n" +
                    "agregando en el YAML front-matter el campo 'tools:' con los nombres EXACTOS de las\n" +
                    "tools gxbrain_* que el agente necesita según sus instrucciones.\n" +
                    "IMPORTANTE: si el cuerpo del agente menciona nombres de tools gxbrain_*, ELIMINALOS\n" +
                    "del cuerpo. El cuerpo debe contener ÚNICAMENTE instrucciones de negocio en lenguaje\n" +
                    "natural, sin referencias a tools. Las tools SOLO deben aparecer en el campo 'tools:'\n" +
                    "del YAML. Mantén TODO el resto del archivo intacto.\n" +
                    "Responde ÚNICAMENTE con el contenido completo del archivo .md,\n" +
                    "sin markdown fences, sin texto antes ni después.\n" +
                    "[/DIRECTIVA INTERNA]\n\n" +
                    "Archivo actual del agente:\n" + body;

                var opts = new LlmRunOptions
                {
                    SessionId = (_chatSessionId ?? _session?.SessionId ?? "agent") + "::validate-tools::" + Guid.NewGuid().ToString("N"),
                    AgentType = "wizard",
                    Model = _agentModel ?? _model,
                    Purpose = "agent-validate-tools",
                    TimeoutSeconds = 60,
                    StaticContext = "## REESCRITOR DE AGENTES (no es un chat)\n" +
                        "Reescribe el archivo .md del agente agregando 'tools: [gxbrain_*, ...]' con los\n" +
                        "nombres exactos de las tools que necesita. NO cambies nada más.\n" +
                        "- NO llames herramientas MCP. NO inspecciones la KB.\n" +
                        "- Responde ÚNICAMENTE con el archivo completo, sin texto extra.\n"
                };

                _chatTurnActive = true;
                LlmResponse resp;
                try { resp = _llmClient.Run(opts, rewritePrompt); }
                finally { _chatTurnActive = false; }

                var rewritten = (resp?.Explanation ?? "").Trim();
                if (string.IsNullOrEmpty(rewritten) || rewritten.Length < 30)
                {
                    Log.Warn($"[GxBrain] ValidateAgentTools: LLM no generó reescritura válida para '{agent.Name}'.");
                    return;
                }

                rewritten = rewritten.TrimStart() + "\n\n# @gxbrain\n";
                File.WriteAllText(sourcePath, rewritten, new UTF8Encoding(false));
                Log.Info($"[GxBrain] ValidateAgentTools: '{agent.Name}' reescrito con marker # @gxbrain en '{sourcePath}'.");

                try { _agentLoader = new AgentLoader(ComputeKnowledgePath(), GxBrainDir()); }
                catch (Exception ex) { Log.Warn("[GxBrain] ValidateAgentTools (reload AgentLoader): " + ex.Message); }
            }
            catch (Exception ex)
            {
                Log.Warn($"[GxBrain] ValidateAgentTools: error validando '{agent.Name}': {ex.Message}");
            }
        }

        // ── Wizard paso a paso: /agent new (sin descripción) ────────────────────────────
        // Cada paso envía una pregunta al usuario y espera su respuesta en el siguiente
        // mensaje del chat. El estado se guarda en _agentWizard (GxBrainCoordinator.cs).
        // Al completar el paso 6 (descripción), se llama al LLM para generar el .md final.
        // Si el usuario escribe cualquier /comando durante el wizard, se cancela.
        internal string ProcessAgentWizardStep(string userResponse)
        {
            if (_agentWizard == null) return "Wizard inactivo.";

            try
            {
                // Procesar la respuesta del paso anterior
                if (_agentWizard.Step > 0 && !string.IsNullOrWhiteSpace(userResponse))
                {
                    switch (_agentWizard.Step)
                    {
                        case 1: _agentWizard.Name = userResponse.Trim(); break;
                        case 2: _agentWizard.Scope = userResponse.Trim().ToLowerInvariant(); break;
                        case 3: _agentWizard.Triggers = userResponse.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length > 0).ToList(); break;
                        case 4: _agentWizard.ObjectTypes = userResponse.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim()).Where(t => t.Length > 0).ToList(); break;
                        case 5: _agentWizard.DependsOn = userResponse.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim()).Where(t => t.Length > 0).ToList(); break;
                        case 6: _agentWizard.Commented = !string.Equals(userResponse.Trim(), "no", StringComparison.OrdinalIgnoreCase); break;
                        case 7: _agentWizard.Description = userResponse.Trim(); break;
                    }
                }

                // Avanzar al siguiente paso
                _agentWizard.Step++;

                var depsText = _agentWizard.DependsOn.Count > 0 && !_agentWizard.DependsOn.Any(d => d == "ninguno")
                    ? string.Join(", ", _agentWizard.DependsOn) : "(ninguno)";

                switch (_agentWizard.Step)
                {
                    case 1:
                        return "🎯 <b>CREACIÓN DE AGENTE — Paso 1/7</b><br><br>" +
                            "¿<b>Nombre</b> del agente?<br>" +
                            "Corto, sin espacios, guiones para separar palabras.<br>" +
                            "Ej: <code>revisor-tenant</code>, <code>auditor-datos</code>";

                    case 2:
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b><br><br>" +
                            "🎯 <b>Paso 2/7 — ¿Alcance?</b><br><br>" +
                            "• <code>kb</code> — solo en ESTA KB<br>" +
                            "• <code>global</code> — en TODAS las KB que usan este plugin<br><br>" +
                            "Responde: <code>kb</code> o <code>global</code>";

                    case 3:
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b> | Alcance: <b>{_agentWizard.Scope}</b><br><br>" +
                            "🎯 <b>Paso 3/7 — ¿Cuándo se dispara?</b><br><br>" +
                            "• <code>on_open</code> — al abrir el objeto<br>" +
                            "• <code>on_create</code> — al crear un objeto nuevo<br>" +
                            "• <code>on_modify</code> — al modificar y grabar<br>" +
                            "• <code>on_manual</code> — solo manual: <code>/agent run &lt;nombre&gt;</code><br><br>" +
                            "Puedes elegir varios, separados por coma. Ej: <code>on_create, on_modify</code>";

                    case 4:
                        var triggersText = _agentWizard.Triggers.Count > 0 ? string.Join(", ", _agentWizard.Triggers) : "(ninguno)";
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b><br>" +
                            $"Triggers: <b>{triggersText}</b><br><br>" +
                            "🎯 <b>Paso 4/7 — ¿Tipos de objeto?</b><br><br>" +
                            "• <code>Transaction</code>, <code>Procedure</code>, <code>WebPanel</code>, <code>Panel</code>, <code>SDT</code>, <code>Table</code><br>" +
                            "Varios separados por coma. Vacío = todos los tipos.<br>" +
                            "Ej: <code>Transaction, Procedure</code>";

                    case 5:
                        var objTypesText = _agentWizard.ObjectTypes.Count > 0 ? string.Join(", ", _agentWizard.ObjectTypes) : "(todos)";
                        var existingAgents = new StringBuilder();
                        if (_agentLoader != null && _agentLoader.All.Count > 0)
                        {
                            existingAgents.Append("<br><br><b>Agentes disponibles:</b><br>");
                            for (int i = 0; i < _agentLoader.All.Count; i++)
                            {
                                var a = _agentLoader.All[i];
                                if (string.Equals(a.Name, _agentWizard.Name, StringComparison.OrdinalIgnoreCase)) continue;
                                existingAgents.Append($"• <code>{WebUtility.HtmlEncode(a.Name)}</code> [{a.Trigger}]<br>");
                            }
                        }
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b><br>" +
                            $"Tipos: <b>{objTypesText}</b><br><br>" +
                            "🎯 <b>Paso 5/7 — ¿Depende de otros agentes?</b><br><br>" +
                            "Nombres de agentes que DEBEN correr antes, separados por coma.<br>" +
                            "Si no depende de nadie, responde: <code>ninguno</code>" +
                            existingAgents.ToString();

                    case 6:
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b><br>" +
                            $"Dependencias: <b>{depsText}</b><br><br>" +
                            "🎯 <b>Paso 6/7 — ¿Código comentado?</b><br><br>" +
                            "• <code>si</code> — el código/reglas se insertan COMENTADOS. El usuario decide si descomentarlos a mano (recomendado).<br>" +
                            "• <code>no</code> — el código se inserta ACTIVO, aplicándose directo en la KB.<br><br>" +
                            "Responde: <code>si</code> o <code>no</code>";

                    case 7:
                        return $"Nombre: <b>{WebUtility.HtmlEncode(_agentWizard.Name)}</b><br>" +
                            $"Dependencias: <b>{depsText}</b><br><br>" +
                            "🎯 <b>Paso 7/7 — ¿Qué debe hacer?</b><br><br>" +
                            "Describe en palabras, con detalle. El LLM lo convertirá en instrucciones formales.<br>" +
                            "Ej: <i>Revisa que toda transacción nueva tenga el atributo EmpresaTenantId. Si no lo tiene, lo agrega.</i>";

                    case 8:
                        // Generar el .md con toda la info recolectada
                        var desc = _agentWizard.Description ?? "";
                        var scope = _agentWizard.Scope == "global" ? "global" : "kb";
                        var triggers = _agentWizard.Triggers.Count > 0
                            ? string.Join(", ", _agentWizard.Triggers.Distinct())
                            : "on_create";
                        var objTypes = _agentWizard.ObjectTypes.Count > 0
                            ? $"[{string.Join(", ", _agentWizard.ObjectTypes.Distinct())}]"
                            : "[]";
                        var deps = _agentWizard.DependsOn.Count > 0 && !_agentWizard.DependsOn.Any(d => d == "ninguno")
                            ? $"\ndepends_on: [{string.Join(", ", _agentWizard.DependsOn.Distinct())}]"
                            : "";

                        var fullDesc = $"Agente llamado {_agentWizard.Name}, alcance {scope}, " +
                            $"se dispara con trigger {triggers}" +
                            (objTypes != "[]" ? $" sobre objetos de tipo {objTypes}" : " sobre cualquier tipo de objeto") +
                            $". El código debe entregarse " + (_agentWizard.Commented ? "COMENTADO (commented: true)" : "ACTIVO sin comentar (commented: false)") +
                            $". Descripción: {desc}" +
                            (deps.Length > 0 ? $". Depende de los agentes: {_agentWizard.DependsOn[0]}" : "");

                        _agentWizard = null;
                        return HandleAgentWizardDirect(fullDesc, scope);

                    default:
                        _agentWizard = null;
                        return "Wizard cancelado.";
                }
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] ProcessAgentWizardStep falló.", ex);
                _agentWizard = null;
                return "Error en el wizard: " + ex.Message;
            }
        }

    }
}
