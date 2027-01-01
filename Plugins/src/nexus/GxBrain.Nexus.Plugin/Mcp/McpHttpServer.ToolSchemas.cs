using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Agents;
using GxBrain.Nexus.Plugin.Mcp.Protocol;

namespace GxBrain.Nexus.Plugin.Mcp
{
    // Definición de las tools MCP expuestas al LLM (esquema JSON-Schema por tool) — ver
    // McpHttpServer.cs para el manejo de la llamada (HandleToolCall) y el resto del servidor HTTP.
    public partial class McpHttpServer
    {
        private const string ContextToolName      = "get_context";
        private const string ValidatePlanToolName   = "validate_plan";
        private const string ApplyPlanToolName      = "apply_plan";
        private const string ProposePhasesToolName  = "propose_phases";
        private const string ConfirmPhasesToolName  = "confirm_phases";
        private const string GetPhaseStatusToolName = "get_phase_status";
        private const string GetPlanStatusToolName  = "get_plan_status";
        private const string AbortPhasesToolName    = "abort_phases";
        private const string RunDocsToolName        = "generate_kb_report";

        // La lista de tools de escritura permitidas a agentes (y su restricción al objeto disparador) vive
        // en AgentWritePolicy (Agents\AgentWritePolicy.cs), única fuente de verdad — issue #5.

        // callerOrigin: header X-GxBrain-Origin de quien pide la lista. Las tools que usan el LLM interno
        // (generate_kb_report) solo se listan para el chat de GeneXus y los agentes.
        private McpToolListResult BuildToolList(string callerOrigin = GxBrain.Core.Validation.CorrectionPolicy.ChatOrigin)
        {
            var definitions = new List<McpToolDefinition>();

            // Tools sintéticas del flujo de escritura (Terminal): validar ANTES de mostrar, aplicar con diff.
            if (_validatePlan != null)
            {
                var actionsDesc = "El plan como STRING de un array JSON: [{\"tool\":\"create_object\",\"parameters\":{...}}, {\"tool\":\"add_event\",\"parameters\":{...}}]. Cada item es una tool de escritura con sus parámetros.";
                var agentRef = BuildWriteToolReferenceForAgents();
                if (!string.IsNullOrEmpty(agentRef))
                    actionsDesc += agentRef;

                var isAgent = _agentContext != null;
                var validateDesc = isAgent
                    ? "Valida y CORRIGE un plan de creación/modificación contra GeneXus (DryRun real + Sentinel). " +
                      "ATENCIÓN: esta tool es ASÍNCRONA para agentes. Devuelve {\"status\":\"validating\",\"planId\":\"...\"}. " +
                      "Después de llamarla, usa get_plan_status(planId) para esperar el resultado final. " +
                      "Una vez que recibas las acciones validadas, devuélvelas en tu respuesta JSON."
                    : "Valida un plan de creación/modificación contra GeneXus (DryRun real) ANTES de mostrárselo al usuario. " +
                      "Si el plan no pasa, devuelve los errores reales de GeneXus para que los corrijas y vuelvas a validar. " +
                      "OBLIGATORIO: para CREAR o MODIFICAR objetos llama esta tool PRIMERO con tu plan; presenta al usuario el plan que devuelve (con su planId) y pide su aprobación. " +
                      "NO llames las tools de escritura una por una para crear/modificar: usa este flujo (validate_plan → apply_plan).";

                definitions.Add(new McpToolDefinition
                {
                    Name        = ValidatePlanToolName,
                    Description = validateDesc,
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["actions"] = new McpProperty
                            {
                                Type        = "string",
                                Description = actionsDesc
                            }
                        },
                        Required = new List<string> { "actions" }
                    }
                });
            }

            if (_applyPlan != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = ApplyPlanToolName,
                    Description = "Aplica un plan YA aprobado por el usuario. Para MODIFICAR abre la ventana de diferencias (diff) en GeneXus y aplica solo si el usuario aprueba el diff; para CREAR ejecuta directo. " +
                                  "Re-valida el plan por seguridad. Llámala SOLO después de que el usuario aprobó el plan que devolvió validate_plan. Pasa el planId que te dio validate_plan.",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["planId"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "El planId que devolvió validate_plan. Es la forma preferida (aplica exactamente el plan validado)."
                            },
                            ["actions"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "Opcional. Solo si no tienes planId: el plan como STRING de array JSON (igual formato que validate_plan). Se re-valida antes de aplicar."
                            },
                            ["confirmed"] = new McpProperty
                            {
                                Type        = "boolean",
                                Description = "Opcional, por defecto false. Solo con solo lectura activo: true únicamente si el usuario confirmó que ya hizo lo que la revisión no pudo comprobar (lo que sí se puede leer y falta sigue faltando)."
                            }
                        }
                    }
                });
            }

            // Pipeline de documentación por secciones: el plugin ejecuta la secuencia completa
            // (extracción + redacción sección por sección + visor HTML + SVGs). La misma vía
            // sirve al Chat (/docs) y al Terminal (esta tool).
            if (_runDocs != null && GxBrain.Core.Validation.CorrectionPolicy.AllowsInternalLlm(callerOrigin, _agentContext != null))
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = RunDocsToolName,
                    Description = "Genera la documentación completa de la KB (reporte funcional y/o técnico, " +
                                  "con diagramas D2 y visor HTML autocontenido — no genera .md, solo .html + " +
                                  "carpeta SVG/ con cada diagrama suelto) mediante el pipeline por secciones " +
                                  "del plugin. USAR SIEMPRE esta tool cuando el usuario pida documentar la KB o " +
                                  "un reporte funcional/técnico — NO redactar el reporte manualmente con " +
                                  "generate_kb_documentation. Corre asíncrona en el plugin: retorna el estado de " +
                                  "inmediato y los archivos aparecen en web/GxBrain/docs del environment.",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["view"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "Qué generar: 'funcional', 'tecnico' o 'ambos' (default)."
                            },
                            ["sketch"] = new McpProperty
                            {
                                Type        = "boolean",
                                Description = "true = diagramas D2 en estilo 'dibujado a mano' (sketch); " +
                                              "false (default) = SVG normal."
                            },
                            ["animate"] = new McpProperty
                            {
                                Type        = "boolean",
                                Description = "true (default) = animación de flujo (líneas animadas) en " +
                                              "Flujos de trabajo/Arquitectura y dependencias; false = líneas fijas."
                            },
                            ["shadow"] = new McpProperty
                            {
                                Type        = "boolean",
                                Description = "true = efecto de sombra en todas las figuras de todos los " +
                                              "diagramas; false (default) = sin sombra."
                            }
                        },
                        Required = new List<string>()
                    }
                });
            }

            // Tools sintéticas del pipeline de fases (Terminal): mismo PhaseOrchestrator que usa el Chat
            // (tarjeta de fases con botones), expuesto aquí como texto plano + tool-calls.
            if (_proposePhases != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = ProposePhasesToolName,
                    Description = "Propone un plan de fases para un pedido grande (varios objetos o cambios extensos). " +
                                  "Úsala ANTES de tocar nada si el pedido conviene trocearlo: divide el trabajo en 2 o más fases atómicas. " +
                                  "Cada objeto va completo en una sola fase; una Transaction que usa claves de otra va después, " +
                                  "y los grupos de subtipos en la fase de la primera Transaction que los usa. " +
                                  "Devuelve un planId para confirmar con confirm_phases tras la aprobación del usuario.",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["phases"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "El plan de fases como STRING de un array JSON: [{\"number\":1,\"description\":\"...\",\"objectNames\":[\"Obj1\"],\"scope\":\"...\"}, ...]. Mínimo 2 fases."
                            }
                        },
                        Required = new List<string> { "phases" }
                    }
                });
            }

            if (_confirmPhases != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = ConfirmPhasesToolName,
                    Description = "Confirma e inicia el plan de fases propuesto por propose_phases, tras aprobación explícita del usuario. " +
                                  "Devuelve la fase 1 a ejecutar (usa validate_plan/apply_plan normalmente para las acciones de esa fase).",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["planId"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "El planId que devolvió propose_phases."
                            }
                        },
                        Required = new List<string> { "planId" }
                    }
                });
            }

            if (_phaseStatus != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = GetPhaseStatusToolName,
                    Description = "Estado del plan de fases en curso: fase actual, total de fases, alcance y resumen de lo ya aplicado en fases anteriores.",
                    InputSchema = new McpInputSchema { Type = "object", Properties = new Dictionary<string, McpProperty>() }
                });
            }

            if (_abortPhases != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = AbortPhasesToolName,
                    Description = "Cancela el plan de fases en curso y revierte (rollback) lo ya aplicado en esta corrida.",
                    InputSchema = new McpInputSchema { Type = "object", Properties = new Dictionary<string, McpProperty>() }
                });
            }

            // Tool para agentes: consulta el resultado de una validación asíncrona iniciada con validate_plan.
            // El agente llama validate_plan, recibe {"status":"validating","planId":"..."}, y consulta
            // periódicamente con get_plan_status(planId) hasta que la validación termine.
            if (_validatePlan != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = GetPlanStatusToolName,
                    Description = "Consulta el estado de una validación asíncrona iniciada con validate_plan. Úsala después de validate_plan para esperar el resultado sin hacer timeout. Pasa el planId que devolvió validate_plan.",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["planId"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "El planId que devolvió validate_plan en su respuesta asíncrona."
                            }
                        },
                        Required = new List<string> { "planId" }
                    }
                });
            }

            // Tool sintética: entrega el contexto que arma cortex (mismo motor que el Chat).
            if (_promptContext != null)
            {
                definitions.Add(new McpToolDefinition
                {
                    Name        = ContextToolName,
                    Description = "Contexto GeneXus para una tarea: reglas/leyes de GxBrain, patrones (RAG) y skills del tipo de objeto detectado, contenido actual del objeto en foco y datos de la KB. " +
                                  "LLAMAR PRIMERO antes de crear/modificar objetos o escribir código GeneXus — no escribas código de memoria, básate en lo que devuelve.",
                    InputSchema = new McpInputSchema
                    {
                        Type       = "object",
                        Properties = new Dictionary<string, McpProperty>
                        {
                            ["prompt"] = new McpProperty
                            {
                                Type        = "string",
                                Description = "El pedido del usuario o lo que vas a hacer (ej: 'modificar el procedure CalcularTotal')."
                            },
                            ["newRequest"] = new McpProperty
                            {
                                Type        = "boolean",
                                Description = "true solo si el usuario acaba de pedir algo nuevo después de terminar lo anterior. " +
                                              "No lo uses al seguir, corregir o completar el pedido en curso. Por defecto false."
                            }
                        },
                        Required = new List<string> { "prompt" }
                    }
                });
            }

            definitions.AddRange(_tools.GetToolSchemas()
                .Where(schema => IsToolInAllowedList(schema.Name)
                              && (_agentContext == null || AgentWritePolicy.IsListedForAgent(schema.Name, AgentWritePolicy.Classify(_tools, schema.Name), _agentContext)))
                .Select(schema => new McpToolDefinition
            {
                Name        = schema.Name,
                Description = schema.Description,
                InputSchema = BuildInputSchema(schema.Parameters)
            }));

            // _allowedTools también filtra las tools sintéticas (validate_plan, get_plan_status, ...): misma regla que tools/call.
            definitions = definitions.Where(d => IsToolInAllowedList(d.Name)
                && (_agentContext == null || AgentWritePolicy.IsSyntheticListedForAgent(d.Name) || _tools.GetAvailableToolNames().Any(n => string.Equals(n, d.Name, StringComparison.OrdinalIgnoreCase)))).ToList();

            // La lista se publica completa aun sin sesión (el cliente no la vuelve a pedir tras el login);
            // tools/call sigue bloqueado por McpLoginGate.

            return new McpToolListResult { Tools = definitions };
        }

        // true si 'name' (con o sin prefijo gxbrain_) está en la lista de tools declaradas del servidor.
        // _allowedTools == null = sin restricción (servidor del chat/terminal).
        private bool IsToolInAllowedList(string name)
        {
            if (_allowedTools == null) return true;
            if (string.IsNullOrWhiteSpace(name)) return false;
            return _allowedTools.Any(t =>
                string.Equals(t, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "gxbrain_" + name, StringComparison.OrdinalIgnoreCase));
        }

        private static McpInputSchema BuildInputSchema(IReadOnlyList<ToolParameter> parameters)
        {
            var schema = new McpInputSchema
            {
                Type       = "object",
                Properties = new Dictionary<string, McpProperty>(),
                Required   = new List<string>()
            };

            if (parameters == null) return schema;

            foreach (var p in parameters)
            {
                schema.Properties[p.Name] = new McpProperty
                {
                    Type        = MapJsonSchemaType(p.Type),
                    Description = p.Description,
                    Enum        = p.AllowedValues != null && p.AllowedValues.Count > 0
                                    ? p.AllowedValues
                                    : null
                };
                if (p.Required) schema.Required.Add(p.Name);
            }

            if (schema.Required.Count == 0) schema.Required = null;
            return schema;
        }

        private static string MapJsonSchemaType(string gxType)
        {
            switch (gxType?.ToLowerInvariant())
            {
                case "boolean": return "boolean";
                case "integer": return "integer";
                case "array":   return "array";
                default:        return "string";
            }
        }

        private string BuildWriteToolReferenceForAgents()
        {
            if (_agentContext == null) return null;
            var writeSchemas = _tools.GetToolSchemas()
                .Where(s => AgentWritePolicy.IsAllowedWriteTool(s.Name))
                .OrderBy(s => s.Name)
                .ToList();
            if (writeSchemas.Count == 0) return null;
            var sb = new System.Text.StringBuilder();
            sb.Append("\n\nPARÁMETROS DE LAS TOOLS DE ESCRITURA (úsalos EXACTAMENTE así en el JSON de 'actions'):\n");
            foreach (var s in writeSchemas)
            {
                var reqParams = s.Parameters.Where(p => p.Required).Select(p => p.Name);
                var optParams = s.Parameters.Where(p => !p.Required).Select(p => p.Name + "?");
                var allParams = string.Join(", ", reqParams.Concat(optParams));
                sb.Append($"  {s.Name}({allParams})\n");
            }
            return sb.ToString();
        }
    }
}
