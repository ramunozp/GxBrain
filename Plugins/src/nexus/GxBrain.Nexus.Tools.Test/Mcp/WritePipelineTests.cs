using System;
using System.Collections.Generic;
using NUnit.Framework;
using Newtonsoft.Json;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Cortex.Context;
using System.Linq;
using GxBrain.Sentinel;
using GxBrain.Sentinel.Execution;
using GxBrain.Nexus.Plugin.Mcp.Execution;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Tests FUNCIONALES del pipeline de escritura (Falla E): el DryRun debe LEER el resultado de
    /// validate_part_syntax (no solo si la tool corrió) y pasarle las variables que el plan declara;
    /// el Sentinel debe corregir con el RAG/skill real del tipo.
    /// </summary>
    [TestFixture]
    public class WritePipelineTests
    {
        // ── Fakes ─────────────────────────────────────────────────────────────

        private sealed class CapturingTools : IGxToolsWrapper
        {
            public Dictionary<string, object> LastValidateParams;
            public Func<Dictionary<string, object>, ToolResult> ValidatePartSyntaxResponse;
            public Func<string, Dictionary<string, object>, ToolResult> DefaultResponse;

            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            {
                if (string.Equals(toolName, "validate_part_syntax", StringComparison.OrdinalIgnoreCase))
                {
                    LastValidateParams = parameters;
                    return ValidatePartSyntaxResponse != null
                        ? ValidatePartSyntaxResponse(parameters)
                        : ToolResult.Ok(new { isValid = true, hasErrors = false });
                }
                if (string.Equals(toolName, "create_object", StringComparison.OrdinalIgnoreCase))
                    return ToolResult.Ok(new { created = true });
                return DefaultResponse != null ? DefaultResponse(toolName, parameters) : ToolResult.Ok(new { });
            }

            // Debe reflejar las tools reales de GxBrain que estos tests usan en sus planes — DryRunEngine
            // rechaza cualquier nombre de tool no registrado aquí como "posible alucinación del modelo"
            // (guardrail real, ver DryRunEngine.ValidateSyntax default case).
            public IEnumerable<string> GetAvailableToolNames() => new List<string>
            {
                "add_event", "add_sdt_variable", "add_variable", "add_rule",
                "set_part_content", "validate_part_syntax", "create_object"
            };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;
        }

        private sealed class CapturingLlm : ILlmRunner
        {
            public string LastPrompt;
            public LlmResponse Response = new LlmResponse { Explanation = "ok", Actions = new List<ToolCallEntry>() };
            public LlmResponse Run(LlmRunOptions options, string promptText)
            {
                LastPrompt = promptText;
                return Response;
            }
        }

        private sealed class FakeKnowledge : IKnowledgeLoader
        {
            public bool HasKnowledge => true;
            public string GetUniversalRag(string prompt = null) => null;
            public string GetUniversalSkills(string prompt = null) => null;
            public string GetTypeRag(string objectType) => "RAG_TIPO_MARKER para " + objectType;
            public string GetTypeSkill(string objectType) => "SKILL_TIPO_MARKER para " + objectType;
            public string GetMentionedRag(string prompt, string excludeType) => null;
            public IReadOnlyList<string> GetAvailableTypes() => new List<string>();
        }

        private static ToolCallEntry Action(string tool, params (string k, string v)[] pars)
        {
            var d = new Dictionary<string, object>();
            foreach (var p in pars) d[p.k] = p.v;
            return new ToolCallEntry { Tool = tool, Parameters = d };
        }

        // ── DryRun: lee el resultado real (el agujero) ─────────────────────────

        [Test]
        public void DryRun_DetectaErrorDeSintaxis_LeyendoElResultado_NoSoloSiLaToolCorrio()
        {
            // validate_part_syntax CORRE OK (Success=true) pero el código NO es válido (isValid=false).
            // Antes el DryRun solo miraba Success → marcaba ejecutable. Ahora debe leer isValid y reportar.
            var tools = new CapturingTools
            {
                ValidatePartSyntaxResponse = _ => ToolResult.Ok(new
                {
                    isValid = false,
                    hasErrors = true,
                    errorText = "ERROR_GX_CAMPO_SDT_INEXISTENTE"
                })
            };
            var dry = new DryRunEngine(tools);

            var actions = new List<ToolCallEntry>
            {
                Action("add_event", ("objectName", "Home"), ("objectType", "WebPanel"),
                                    ("eventCode", "&Message.CampoQueNoExiste = 1"))
            };

            var result = dry.Validate(null, actions);

            Assert.That(result.Executable, Is.False, "código inválido NO debe ser ejecutable");
            Assert.That(string.Join(" | ", result.Errores), Does.Contain("ERROR_GX_CAMPO_SDT_INEXISTENTE"));
        }

        [Test]
        public void DryRun_CodigoValido_EsEjecutable()
        {
            var tools = new CapturingTools
            {
                ValidatePartSyntaxResponse = _ => ToolResult.Ok(new { isValid = true, hasErrors = false })
            };
            var dry = new DryRunEngine(tools);

            var actions = new List<ToolCallEntry>
            {
                Action("add_event", ("objectName", "Home"), ("objectType", "WebPanel"), ("eventCode", "&x = 1"))
            };

            var result = dry.Validate(null, actions);
            Assert.That(result.Executable, Is.True);
        }

        [Test]
        public void DryRun_PasaLasVariablesDelPlan_ComoPendingVariables()
        {
            var tools = new CapturingTools();   // validate devuelve isValid=true por defecto
            var dry = new DryRunEngine(tools);

            var actions = new List<ToolCallEntry>
            {
                Action("add_sdt_variable", ("objectName", "Home"), ("variableName", "Messages"),
                                           ("sdtName", "Messages"), ("isCollection", "true")),
                Action("add_variable", ("objectName", "Home"), ("variableName", "contador"), ("dataType", "Numeric"), ("length", "4")),
                Action("add_event", ("objectName", "Home"), ("objectType", "WebPanel"), ("eventCode", "&Messages.Add(&Message)"))
            };

            var result = dry.Validate(null, actions);

            Assert.That(tools.LastValidateParams, Is.Not.Null, "se llamó a validate_part_syntax");
            Assert.That(tools.LastValidateParams.ContainsKey("pendingVariables"), Is.True, "se pasaron las pendingVariables");
            var pv = tools.LastValidateParams["pendingVariables"].ToString();
            Assert.That(pv, Does.Contain("Messages"),   "incluye la variable SDT");
            Assert.That(pv, Does.Contain("sdtName"),    "con su sdtName");
            Assert.That(pv, Does.Contain("contador"),   "incluye la variable primitiva");
            Assert.That(result.Executable, Is.True);
        }

        // ── Sentinel: corrige con el RAG/skill real del tipo ───────────────────

        [Test]
        public void Sentinel_AlCorregir_InyectaElRagYSkillRealDelTipo()
        {
            // DryRun falla (código inválido) → el Sentinel pide corrección al LLM. El prompt de corrección
            // debe incluir el RAG y el skill del tipo (antes solo tenía un rule-set de 2 líneas).
            // ValidateStrong aplica las acciones al objeto temporal e inspecciona los errores de las tools.
            // No llama validate_part_syntax en este path — el fallo debe venir de la tool de modificación.
            var tools = new CapturingTools
            {
                DefaultResponse = (tool, _) =>
                    string.Equals(tool, "add_event", StringComparison.OrdinalIgnoreCase)
                        ? ToolResult.Fail("ERROR_GX_CAMPO_SDT_INEXISTENTE: codigo malo")
                        : ToolResult.Ok(new { })
            };
            var dry = new DryRunEngine(tools);
            var llm = new CapturingLlm();
            var sentinel = new SentinelSvc(llm, dry, new FakeKnowledge());

            var llmResponse = JsonConvert.SerializeObject(new
            {
                explanation = "x",
                actions = new[]
                {
                    new { tool = "add_event", parameters = new Dictionary<string, object>
                        { { "objectName", "Home" }, { "objectType", "WebPanel" }, { "eventCode", "codigo malo" } } }
                }
            });

            var res = sentinel.Refine(null, llmResponse, "WebPanel");

            Assert.That(llm.LastPrompt, Is.Not.Null, "el Sentinel pidió corrección");
            Assert.That(llm.LastPrompt, Does.Contain("RAG_TIPO_MARKER"),   "el corrector recibe el RAG del tipo (Falla E1)");
            Assert.That(llm.LastPrompt, Does.Contain("SKILL_TIPO_MARKER"), "el corrector recibe el skill del tipo (Falla E1)");
            Assert.That(res, Is.Not.Null);
        }

        // ── ExecutionEngine: rollback de variables (bug del escaneo) ───────────

        private sealed class RecordingTools : IGxToolsWrapper
        {
            public readonly List<(string tool, Dictionary<string, object> pars)> Calls
                = new List<(string, Dictionary<string, object>)>();
            public string FailTool;   // esta tool devuelve siempre error → dispara rollback

            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            {
                Calls.Add((toolName, parameters));
                if (string.Equals(toolName, FailTool, StringComparison.OrdinalIgnoreCase))
                    return ToolResult.Fail("fallo simulado de " + toolName);
                if (string.Equals(toolName, "get_events_part", StringComparison.OrdinalIgnoreCase))
                    return ToolResult.Ok(new { events = "Event Start\nEndEvent" });
                if (string.Equals(toolName, "get_variables_part", StringComparison.OrdinalIgnoreCase))
                    return ToolResult.Ok(new { variables = new object[0] });
                return ToolResult.Ok(new { ok = true });
            }
            public IEnumerable<string> GetAvailableToolNames() => new List<string>();
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;
        }

        [Test]
        public void ExecutionEngine_AlFallar_RevierteLaVariableAgregada_ConRemoveVariable()
        {
            // add_sdt_variable tiene éxito; el add_event posterior FALLA → debe revertirse la variable.
            var tools = new RecordingTools { FailTool = "add_event" };
            var engine = new ExecutionEngine(tools, new RollbackManager());

            var actions = new List<ToolCallEntry>
            {
                Action("add_sdt_variable", ("objectName", "Home"), ("objectType", "WebPanel"),
                                           ("variableName", "Messages"), ("sdtName", "Messages"), ("isCollection", "true")),
                Action("add_event", ("objectName", "Home"), ("objectType", "WebPanel"), ("eventCode", "&Messages.Add(...)"))
            };

            var result = engine.Execute(null, actions);

            Assert.That(result.Success, Is.False);
            Assert.That(result.RolledBack, Is.True);

            // El rollback DEBE haber llamado remove_variable para la variable agregada (antes no existía → huérfana).
            var removed = tools.Calls.FirstOrDefault(c =>
                string.Equals(c.tool, "remove_variable", StringComparison.OrdinalIgnoreCase));
            Assert.That(removed.tool, Is.EqualTo("remove_variable"), "el rollback debe quitar la variable");
            Assert.That(removed.pars["variableName"].ToString(), Is.EqualTo("Messages"));
        }
    }
}
