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

        // #2: funciones estándar de GeneXus (IsEmpty) no deben reportarse como inexistentes.
        [TestCase("Error('obligatorio') If IsEmpty(TrnNombre);")]
        [TestCase("Error('obligatorio') If TrnNombre.IsEmpty();")]
        public void IsEmpty_EsFuncionEstandar_NoSeRechaza(string rule)
        {
            var tools = new ScriptedTools { SyntaxValid = false };
            var plan = new List<ToolCallEntry> { Call("add_rule", ("objectName", "Cliente"), ("rule", rule)) };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsFalse(r.Errors.Any(e => e.Issue.Contains("IsEmpty")),
                "IsEmpty es función estándar de GeneXus; no debe reportarse como inexistente.");
        }

        // #3: Default/NoAccept sobre un atributo que el MISMO plan crea no debe rechazarse.
        [Test]
        public void Default_SobreAtributoDelMismoPlan_NoSeRechaza()
        {
            var tools = new ScriptedTools { SyntaxValid = false }; // atributo NO existe en la KB
            var plan = new List<ToolCallEntry>
            {
                Call("create_object", ("objectName", "Trn"), ("objectType", "Transaction")),
                Call("add_transaction_attribute", ("objectName", "Trn"), ("objectType", "Transaction"),
                     ("attributeName", "TrnActivo"), ("dataType", "Boolean")),
                Call("add_rule", ("objectName", "Trn"), ("rule", "Default(TrnActivo, True);"))
            };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsFalse(r.Errors.Any(e => e.IsBlocking && e.Rule == "R5" && e.Issue.Contains("TrnActivo")),
                "el atributo lo crea el propio plan antes de la regla.");
        }

        // #3: la PK automática "{Trn}Id" de una transacción del plan también cuenta como existente.
        [Test]
        public void Default_SobrePkAutomaticaDelMismoPlan_NoSeRechaza()
        {
            var tools = new ScriptedTools { SyntaxValid = false };
            var plan = new List<ToolCallEntry>
            {
                Call("create_object", ("objectName", "Trn"), ("objectType", "Transaction")),
                Call("add_rule", ("objectName", "Trn"), ("rule", "Default(TrnId, 0);"))
            };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsFalse(r.Errors.Any(e => e.IsBlocking && e.Rule == "R5" && e.Issue.Contains("TrnId")));
        }

        // #3 (regresión): un atributo que NO existe ni lo crea el plan sigue bloqueando.
        [Test]
        public void Default_SobreAtributoInexistente_SigueBloqueando()
        {
            var tools = new ScriptedTools { SyntaxValid = false };
            var plan = new List<ToolCallEntry>
            {
                Call("add_rule", ("objectName", "Cliente"), ("rule", "Default(AtributoFantasma, 1);"))
            };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsTrue(r.Errors.Any(e => e.IsBlocking && e.Rule == "R5" && e.Issue.Contains("AtributoFantasma")));
        }

        // La clave de una transacción usada como referencia en otra transacción del mismo plan, sin
        // dataType: es válido en GeneXus. Ni R2 (sin tipo) ni R3 (duplicado) deben bloquear.
        [Test]
        public void ClaveDeOtraTransaccionDelPlan_SinDataType_NoBloquea()
        {
            var tools = new ScriptedTools();
            var plan = new List<ToolCallEntry>
            {
                Call("create_object", ("objectName", "Grupo"), ("objectType", "Transaction")),
                Call("add_transaction_attribute", ("objectName", "Grupo"), ("attributeName", "GrupoNombre"), ("dataType", "VarChar")),
                Call("create_object", ("objectName", "Item"), ("objectType", "Transaction")),
                Call("add_transaction_attribute", ("objectName", "Item"), ("attributeName", "GrupoId")),
                Call("add_transaction_attribute", ("objectName", "Item"), ("attributeName", "GrupoNombre"))
            };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsFalse(r.Errors.Any(e => e.Rule == "R2" || e.Rule == "R3"),
                string.Join(" | ", r.Errors.Select(e => e.Rule + ": " + e.Issue)));
        }

        // Subtipos que crea el mismo plan (create_subtype_group / add_subtype) usados sin dataType, y
        // ServerNow() en una regla: nada de eso bloquea.
        [Test]
        public void SubtiposDelPlanYServerNow_NoBloquean()
        {
            var tools = new ScriptedTools { SyntaxValid = false };
            var plan = new List<ToolCallEntry>
            {
                Call("create_object", ("objectName", "Grupo"), ("objectType", "Transaction")),
                Call("create_subtype_group", ("groupName", "Rol"), ("description", "d"), ("subtypes", "RolGrupoId:GrupoId, OtroGrupoId : GrupoId")),
                Call("add_subtype", ("groupName", "Rol"), ("subtypeName", "TercerGrupoId"), ("supertype", "GrupoId")),
                Call("create_object", ("objectName", "Item"), ("objectType", "Transaction")),
                Call("add_transaction_attribute", ("objectName", "Item"), ("attributeName", "RolGrupoId")),
                Call("add_transaction_attribute", ("objectName", "Item"), ("attributeName", "OtroGrupoId")),
                Call("add_transaction_attribute", ("objectName", "Item"), ("attributeName", "TercerGrupoId")),
                Call("add_rule", ("objectName", "Item"), ("rule", "Default(RolGrupoId, 1); ItemFecha = ServerNow() on BeforeValidate;"))
            };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsFalse(r.Errors.Any(e => e.IsBlocking && (e.Rule == "R2" || e.Issue.Contains("ServerNow") || e.Issue.Contains("RolGrupoId"))),
                string.Join(" | ", r.Errors.Select(e => e.Rule + ": " + e.Issue)));
        }

        // El mismo atributo dos veces en la MISMA transacción sí es duplicado.
        [Test]
        public void MismoAtributoEnLaMismaTransaccion_EsDuplicado()
        {
            var tools = new ScriptedTools();
            var plan = new List<ToolCallEntry>
            {
                Call("add_transaction_attribute", ("objectName", "Item"), ("attributeName", "ItemNota"), ("dataType", "VarChar")),
                Call("add_transaction_attribute", ("objectName", "Item"), ("attributeName", "ItemNota"), ("dataType", "VarChar"))
            };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsTrue(r.Errors.Any(e => e.IsBlocking && e.Rule == "R3" && e.ActionIndex == 1));
        }

        // Un atributo que no existe y que el plan no define sigue exigiendo dataType.
        [Test]
        public void AtributoNuevoSinTipoYNoDefinidoPorElPlan_SigueBloqueando()
        {
            var tools = new ScriptedTools();
            var plan = new List<ToolCallEntry>
            {
                Call("add_transaction_attribute", ("objectName", "Item"), ("attributeName", "ItemFantasma"))
            };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsTrue(r.Errors.Any(e => e.IsBlocking && e.Rule == "R2"));
        }

        // Una clave automática con tipo o largo explícito no se descarta: es la forma de fijar su tipo.
        [Test]
        public void ClaveAutomaticaConTipo_NoSeDescarta()
        {
            var plan = new List<ToolCallEntry>
            {
                Call("create_object", ("objectName", "Envio"), ("objectType", "Transaction")),
                Call("add_transaction_attribute", ("objectName", "Envio"), ("objectType", "Transaction"), ("attributeName", "EnvioId"),
                    ("dataType", "Numeric"), ("length", 9), ("isPrimaryKey", true)),
                Call("add_transaction_attribute", ("objectName", "Envio"), ("objectType", "Transaction"), ("attributeName", "EnvioId"), ("isPrimaryKey", true))
            };

            var r = PlanPreValidator.Validate(plan, new ScriptedTools(), Session());

            Assert.That(r.ActionsToStrip, Does.Not.Contain(1), "la clave con tipo se descartó");
            Assert.That(r.ActionsToStrip, Does.Contain(2), "la clave sin tipo debe seguir descartándose");
        }

        // Métodos y funciones de GeneXus (listados o no) nunca bloquean: decide la validación real.
        [TestCase("Error('cerrada') if Update and OportunidadEtapa.GetOldValue() >= 5;")]
        [TestCase("Error('x') if OportunidadEtapa.MetodoNoListado();")]
        [TestCase("Error('x') if FuncionNoListada(OportunidadEtapa) = 1;")]
        [TestCase("Error('Falta el dato (obligatorio) For Each Cosa') if IsNull(OportunidadEtapa); // Otra(1)")]
        [TestCase("msg(\"ver http://x (nota)\"); &x.SetNull(); &Texto = &n.ToFormattedString();")]
        public void FuncionesYMetodos_NoBloquean(string rule)
        {
            var tools = new ScriptedTools { SyntaxValid = false };
            var plan = new List<ToolCallEntry> { Call("add_rule", ("objectName", "Cliente"), ("rule", rule)) };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsFalse(r.HasBlockingErrors, string.Join(" | ", r.Errors.Select(e => e.Issue)));
        }

        // Invocar un objeto que la KB no tiene sí es una referencia inequívoca.
        [TestCase("ProcFantasma.Call(1);")]
        [TestCase("&x = ProcFantasma.Udp();")]
        [TestCase("Call(ProcFantasma, 1);")]
        [TestCase("Modulo.ProcFantasma.Call();")]
        public void InvocarObjetoInexistente_Bloquea(string rule)
        {
            var tools = new ScriptedTools { SyntaxValid = false };
            var plan = new List<ToolCallEntry> { Call("add_rule", ("objectName", "Cliente"), ("rule", rule)) };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsTrue(r.Errors.Any(e => e.IsBlocking && e.Issue.Contains("ProcFantasma")));
        }

        [TestCase("ProcReal.Call(1); &x.Call(); Call(&Programa); Call('afuera');")]
        [TestCase("ProcNuevo.Call();")]
        [TestCase("For Each where ItemId = 1\nendfor\nFor Each Line in Grid1\nendfor\nFor Each\n    Do 'Sub'\nendfor")]
        public void ReferenciasValidas_NoBloquean(string code)
        {
            var tools = new ScriptedTools { SyntaxValid = false };
            tools.Existing.Add("ProcReal");
            var plan = new List<ToolCallEntry>
            {
                Call("create_object", ("objectName", "ProcNuevo"), ("objectType", "Procedure")),
                Call("set_part_content", ("objectName", "Cliente"), ("partName", "SourcePart"), ("content", code))
            };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsFalse(r.HasBlockingErrors, string.Join(" | ", r.Errors.Select(e => e.Issue)));
        }

        // Lo que el propio plan crea o libera antes no se juzga contra el estado actual de la KB.
        [Test]
        public void SdtDelPlanYObjetoRecreado_NoBloquean()
        {
            var tools = new ScriptedTools();
            tools.Existing.Add("Viejo");
            var plan = new List<ToolCallEntry>
            {
                Call("create_object", ("objectName", "SdtNuevo"), ("objectType", "SDT")),
                Call("add_sdt_item", ("objectName", "SdtNuevo"), ("itemName", "Dato")),
                Call("delete_object", ("objectName", "Viejo")),
                Call("create_object", ("objectName", "Viejo"), ("objectType", "Procedure"))
            };

            var r = PlanPreValidator.Validate(plan, tools, Session());

            Assert.IsFalse(r.HasBlockingErrors, string.Join(" | ", r.Errors.Select(e => e.Issue)));
        }

        // Plan real de 12 acciones (fórmulas, segundo nivel y GetOldValue en una regla).
        [Test]
        public void PlanRealConGetOldValue_NoBloquea()
        {
            string json;
            using (var stream = typeof(PlanPreValidatorTests).Assembly.GetManifestResourceStream("plan-oportunidad-getoldvalue.json"))
            using (var reader = new System.IO.StreamReader(stream))
                json = reader.ReadToEnd();
            var plan = Newtonsoft.Json.JsonConvert.DeserializeObject<List<ToolCallEntry>>(json);

            var r = PlanPreValidator.Validate(plan, new ScriptedTools { SyntaxValid = false }, Session());

            Assert.AreEqual(12, plan.Count);
            Assert.IsFalse(r.HasBlockingErrors, string.Join(" | ", r.Errors.Select(e => e.Issue)));
        }
    }
}
