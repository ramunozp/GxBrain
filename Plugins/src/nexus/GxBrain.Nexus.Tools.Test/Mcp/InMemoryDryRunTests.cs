using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Validation;
using GxBrain.Sentinel.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>DryRun: decisión memoria/temporal por grupo y formato de los rechazos en memoria.</summary>
    [TestFixture]
    public class InMemoryDryRunTests
    {
        private static readonly SessionContext Session = new SessionContext("test-mem", "Data Source=test");

        private sealed class Stub : IKbTool
        {
            public Stub(string name) { Name = name; }
            public string Name { get; }
            public string Description => string.Empty;
            public IReadOnlyList<ToolParameter> Parameters => new List<ToolParameter>();
            public IReadOnlyList<string> ApplicableTypes => null;
            public string RequiredPart => null;
            public bool IsReadOnly => true;
            public bool RequiresDiffApproval => false;
            public ToolResult Execute(SessionContext session, IReadOnlyDictionary<string, object> parameters) => ToolResult.Ok(null);
            public string DescribeAction(IReadOnlyDictionary<string, object> p) => Name;
        }

        private sealed class FakeTools : IGxToolsWrapper
        {
            public readonly List<string> Calls = new List<string>();
            public Dictionary<string, object> MemoryParams;
            public InMemoryValidationResult Memory = new InMemoryValidationResult { Status = InMemoryValidationResult.Valid };

            public ToolResult Invoke(string toolName, Dictionary<string, object> p, SessionContext session)
            {
                Calls.Add(toolName);
                if (toolName == DryRunSupport.ValidateInMemory)
                {
                    MemoryParams = p;
                    return ToolResult.Ok(Memory);
                }
                if (toolName == DryRunSupport.DeleteTemporaries) return ToolResult.Ok(new List<string>());
                if (toolName == "check_object_exists") return ToolResult.Ok(new { exists = false, objectType = "unknown" });
                return ToolResult.Ok(new { ok = true });
            }

            public IEnumerable<string> GetAvailableToolNames() => new[] { "create_object", "set_part_content", "delete_object", "check_object_exists" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName)
                => toolName == DryRunSupport.ValidateInMemory || toolName == DryRunSupport.DeleteTemporaries
                    ? new Stub(toolName) : null;
        }

        private static ToolCallEntry A(string tool, params (string k, object v)[] ps)
            => new ToolCallEntry { Tool = tool, Parameters = ps.ToDictionary(x => x.k, x => x.v) };

        private static ToolCallEntry Create(string name, string type) => A("create_object", ("objectName", name), ("objectType", type));
        private static ToolCallEntry Code(string name, string type, string content, string part = "SourcePart")
            => A("set_part_content", ("objectName", name), ("objectType", type), ("partName", part), ("content", content));

        [Test]
        public void ProcedureNuevo_Valido_NoCreaTemporales()
        {
            var tools = new FakeTools();
            var r = new DryRunEngine(tools).ValidateStrong(Session, new[] { Create("Calcula", "Procedure"), Code("Calcula", "Procedure", "&Total = 1") });

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(tools.Calls, Does.Not.Contain("create_object"));
        }

        [Test]
        public void ProcedureNuevo_Rechazado_InformaSinTemporales()
        {
            var tools = new FakeTools
            {
                Memory = new InMemoryValidationResult { Status = InMemoryValidationResult.Rejected, Error = "GeneXus rechazó guardar X" }
            };
            var r = new DryRunEngine(tools).ValidateStrong(Session, new[] { Create("Calcula", "Procedure"), Code("Calcula", "Procedure", "x") });

            Assert.That(r.Executable, Is.False);
            Assert.That(r.Errores, Is.EqualTo(new[] { "Procedure:Calcula: GeneXus rechazó guardar X" }));
            Assert.That(tools.Calls, Does.Not.Contain("create_object"));
        }

        [Test]
        public void TransaccionNueva_Valida_PasaNombresTemporalesYNoCreaElObjeto()
        {
            var tools = new FakeTools();
            var r = new DryRunEngine(tools).ValidateStrong(Session, new[]
            {
                Create("Cliente", "Transaction"),
                A("add_transaction_attribute", ("objectName", "Cliente"), ("objectType", "Transaction"),
                    ("attributeName", "ClienteNombre"), ("dataType", "VarChar")),
                A("add_transaction_attribute", ("objectName", "Cliente"), ("objectType", "Transaction"),
                    ("attributeName", "PaisId"))
            });

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(tools.Calls, Does.Not.Contain("create_object"));
            var names = (IDictionary<string, string>)tools.MemoryParams["attributeTempNames"];
            Assert.That(names.Keys, Is.EquivalentTo(new[] { "ClienteId", "ClienteNombre" }));
            Assert.That(names["ClienteNombre"], Is.EqualTo("GxBTmp_ClienteNombre"));
        }

        [TestCase(InMemoryValidationResult.Rejected)]
        [TestCase(InMemoryValidationResult.Unsupported)]
        public void TransaccionNueva_NoConcluyente_UsaTemporalesYBorraEnUnaLlamada(string status)
        {
            var tools = new FakeTools { Memory = new InMemoryValidationResult { Status = status, Error = "x" } };
            var r = new DryRunEngine(tools).ValidateStrong(Session, new[] { Create("Cliente", "Transaction") });

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(tools.Calls, Does.Contain("create_object"));
            Assert.That(tools.Calls, Does.Contain(DryRunSupport.DeleteTemporaries));
        }

        private static string Reason(string name, string type, ToolCallEntry[] group, params ToolCallEntry[] others)
            => InMemoryEligibility.FallbackReason(name, type, group, others);

        [Test]
        public void Elegibilidad_PorTipoYAccion()
        {
            Assert.That(Reason("P", "Procedure", new[] { Code("P", "Procedure", "x") }), Is.Null);
            Assert.That(Reason("T", "Transaction", new[] { Create("T", "Transaction") }), Is.Null);
            Assert.That(Reason("T", "Transaction", new[] { Code("T", "Transaction", "x", "RulesPart") }), Is.EqualTo("transaccion-existente"));
            Assert.That(Reason("W", "WebPanel", new[] { Create("W", "WebPanel") }), Does.StartWith("tipo-no-soportado"));
            Assert.That(Reason("P", "Procedure", new[] { A("add_sdt_variable", ("objectName", "P")) }), Does.StartWith("accion-no-soportada"));
        }

        private static ToolCallEntry MoveTo(string name, string type, string target)
            => A("move_object_to_folder", ("objectName", name), ("objectType", type), ("targetFolder", target));

        [Test]
        public void Elegibilidad_MoverDeModulo_NoImpideValidarEnMemoria()
        {
            Assert.That(Reason("P", "Procedure", new[] { Create("P", "Procedure"), MoveTo("P", "Procedure", "Ventas") }), Is.Null);
            Assert.That(Reason("T", "Transaction", new[] { Create("T", "Transaction"), MoveTo("T", "Transaction", "Ventas") }), Is.Null);
        }

        [Test]
        public void Elegibilidad_ModuloNuevo()
        {
            var module = new[] { Create("Ventas", "Module") };

            Assert.That(Reason("Ventas", "Module", module), Is.Null);
            Assert.That(Reason("Ventas", "Module", module, MoveTo("P", "Procedure", "Ventas")), Is.EqualTo("destino-de-movimientos"));
            Assert.That(Reason("Ventas", "Module", new[] { MoveTo("Ventas", "Module", "Otro") }), Does.StartWith("tipo-no-soportado"));
        }

        [Test]
        public void Elegibilidad_ReferenciasEntreObjetosDelPlan()
        {
            var caller = new[] { Create("Llama", "Procedure"), Code("Llama", "Procedure", "Calcula.Call(&Otro)") };
            var callee = new[] { Create("Calcula", "Procedure") };

            Assert.That(Reason("Llama", "Procedure", caller, callee), Is.EqualTo("depende-del-plan:Calcula"));
            Assert.That(Reason("Calcula", "Procedure", callee, caller), Is.EqualTo("referenciado-por-el-plan:Calcula"));
            // Una variable con el mismo nombre que otro objeto no es una referencia.
            Assert.That(Reason("Llama", "Procedure", new[] { Code("Llama", "Procedure", "&Calcula = 1") }, callee), Is.Null);
        }

        [Test]
        public void Rechazo_EnCopiaOTransaccion_SeConfirmaConTemporales()
        {
            Assert.That(InMemoryEligibility.RejectionNeedsConfirmation("Procedure", new[] { Create("P", "Procedure") }), Is.False);
            Assert.That(InMemoryEligibility.RejectionNeedsConfirmation("Procedure", new[] { Code("P", "Procedure", "x") }), Is.True);
            Assert.That(InMemoryEligibility.RejectionNeedsConfirmation("Transaction", new[] { Create("T", "Transaction") }), Is.True);
        }

        [Test]
        public void Formato_IgualAlDeLasToolsDeEscritura()
        {
            var text = RejectionFormatter.FormatText("Calcula", "Procedure",
                new[] { Create("Calcula", "Procedure"), Code("Calcula", "Procedure", "&X = Nada") }, "src0216: atributo inválido");

            Assert.That(text, Does.StartWith("GeneXus rechazó guardar 'Procedure:Calcula' (SourcePart): "));
            Assert.That(text, Does.Contain("DETALLE DE GENEXUS:"));
            Assert.That(text, Does.Contain("src0216"));
            Assert.That(text, Does.Contain("&X = Nada"));
        }
    }
}
