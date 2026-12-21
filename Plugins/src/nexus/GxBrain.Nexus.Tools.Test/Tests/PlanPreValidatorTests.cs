using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Validation;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class PlanPreValidatorTests
    {
        // Invocador falso: responde check_object_exists según un diccionario y registra las llamadas.
        private class ScriptedTools : IGxToolsWrapper
        {
            public HashSet<string> Existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public bool FailExistence;
            public bool SyntaxValid = true;
            public List<Dictionary<string, object>> SyntaxCalls = new List<Dictionary<string, object>>();

            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            {
                if (toolName == "check_object_exists")
                {
                    if (FailExistence) return ToolResult.Fail("KB no disponible");
                    var n = (string)parameters["objectName"];
                    return ToolResult.Ok(new { exists = Existing.Contains(n) });
                }
                if (toolName == "validate_part_syntax")
                {
                    SyntaxCalls.Add(parameters);
                    return ToolResult.Ok(new { isValid = SyntaxValid });
                }
                return ToolResult.Ok(null);
            }

            public IEnumerable<string> GetAvailableToolNames() => new List<string>();
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => false;
            public IKbTool GetTool(string toolName) => null;
        }

        private static SessionContext Session() => new SessionContext("test", "Data Source=test");

        private static ToolCallEntry Call(string tool, params (string k, object v)[] ps)
        {
            var d = new Dictionary<string, object>();
            foreach (var (k, v) in ps) d[k] = v;
            return new ToolCallEntry { Tool = tool, Parameters = d };
        }

        // #6: consulta fallida → advertencia inconclusa, nunca bloqueo
        [Test]
        public void ConsultaFallida_ProduceAdvertenciaNoBloqueante()
        {
            var tools = new ScriptedTools { FailExistence = true };
            var plan = new List<ToolCallEntry>
            {
                Call("create_object", ("objectName", "Cliente")),
                Call("add_sdt_item", ("objectName", "SdtX")),
                Call("add_rule", ("objectName", "Cliente"), ("rule", "NoAccept(ClienteNombre);"))
            };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsFalse(r.HasBlockingErrors);
            Assert.IsTrue(r.Errors.Any(e => e.IsInconclusive && e.ToolName == "create_object"));
            Assert.IsTrue(r.Errors.Any(e => e.IsInconclusive && e.ToolName == "add_sdt_item"));
            Assert.IsTrue(r.Errors.Any(e => e.IsInconclusive && e.Rule == "R5"));
            StringAssert.Contains("No se pudo verificar", r.Errors[0].Issue);
        }

        // #7: add_rule usa "rule" y add_event usa eventName/eventCode
        [Test]
        public void AddRule_ValidaReferenciasDelParametroRule()
        {
            // Sintaxis inválida: la revalidación no debe descartar el error de referencia
            var tools = new ScriptedTools { SyntaxValid = false };
            var plan = new List<ToolCallEntry>
            {
                Call("add_rule", ("objectName", "Cliente"), ("rule", "NoAccept(AtributoFantasma);"))
            };
            var r = PlanPreValidator.Validate(plan, tools, Session());
            Assert.IsTrue(r.Errors.Any(e => e.IsBlocking && e.Rule == "R5" && e.Issue.Contains("AtributoFantasma")));
        }

        [Test]
        public void AddEvent_ValidaReferenciasDeEventCode_YEnvuelveElEvento()
        {
            var tools = new ScriptedTools { SyntaxValid = true };
            var plan = new List<ToolCallEntry>
            {
                Call("add_event", ("objectName", "Cliente"), ("eventName", "Guardar"),
                     ("eventCode", "For Each TablaFantasma\nEndfor")),
                Call("add_variable", ("objectName", "Cliente"), ("variableName", "Contador"), ("dataType", "Numeric"))
            };
            var r = PlanPreValidator.Validate(plan, tools, Session());

            // El bloqueo de referencia se detectó y luego la sintaxis válida lo descarta (R5 de esa acción)
            Assert.AreEqual(1, tools.SyntaxCalls.Count);
            var call = tools.SyntaxCalls[0];
            Assert.IsTrue(call.ContainsKey("code"));
            Assert.IsFalse(call.ContainsKey("content"));
            Assert.AreEqual("EventsPart", call["partName"]);
            StringAssert.StartsWith("Event 'Guardar'", (string)call["code"]);
            StringAssert.Contains("EndEvent", (string)call["code"]);
            StringAssert.Contains("Contador", (string)call["pendingVariables"]);
        }

        // #8: un bloque válido no debe borrar otros bloqueos (create_object duplicado)
        [Test]
        public void PlanMixto_DuplicadoSigueBloqueandoAunqueLaSintaxisPase()
        {
            var tools = new ScriptedTools { SyntaxValid = true };
            tools.Existing.Add("Cliente");
            var plan = new List<ToolCallEntry>
            {
                Call("create_object", ("objectName", "Cliente")),
                Call("add_rule", ("objectName", "Otro"), ("rule", "NoAccept(AtributoFantasma);"))
            };
            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsTrue(r.HasBlockingErrors);
            Assert.IsTrue(r.Errors.Any(e => e.IsBlocking && e.Rule == "R4"), "el duplicado debe seguir bloqueando");
            Assert.IsFalse(r.Errors.Any(e => e.IsBlocking && e.Rule == "R5"), "el error de referencia revalidado debe caer");
        }
    }
}
