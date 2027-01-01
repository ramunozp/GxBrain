using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Tools.Tools.Transaction;
using GxBrain.Sentinel.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Guardado conjunto de una Transaction: qué acciones se agrupan y qué pasa cuando el lote falla.
    /// </summary>
    [TestFixture]
    public class TransactionBatchTests
    {
        private static readonly SessionContext Session = new SessionContext("test-batch", "Data Source=test");

        // KB simulada con la tool de lote disponible. El lote es todo o nada.
        private sealed class BatchKb : IGxToolsWrapper
        {
            public readonly List<string> Calls = new List<string>();
            public readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public bool FailBatch;
            public string FailAttributeSuffix;

            public ToolResult Invoke(string toolName, Dictionary<string, object> p, SessionContext session)
            {
                Calls.Add(toolName);
                string name = Get(p, "objectName");
                switch (toolName)
                {
                    case "build_transaction":
                    {
                        var actions = (IList<ToolCallEntry>)p["actions"];
                        if (FailBatch || actions.Any(a => IsFailing(a.Parameters))) return ToolResult.Fail("falla del lote");
                        var results = actions.Select(a => a.Tool == "create_object"
                            ? Create(a.Parameters) : Add(a.Parameters)).ToList();
                        return ToolResult.Ok(new TransactionBatchResult { Results = results });
                    }
                    case "create_object":
                        return ToolResult.Ok(Create(p));
                    case "add_transaction_attribute":
                        return IsFailing(p) ? ToolResult.Fail("falla simulada") : ToolResult.Ok(Add(p));
                    case "delete_object":
                        Names.Remove(name);
                        return ToolResult.Ok(new { deleted = name });
                    case "check_object_exists":
                        return ToolResult.Ok(new { exists = Names.Contains(name), objectType = "Transaction" });
                    default:
                        return ToolResult.Ok(new { ok = true });
                }
            }

            private bool IsFailing(Dictionary<string, object> p)
                => FailAttributeSuffix != null
                   && Get(p, "attributeName")?.EndsWith(FailAttributeSuffix, StringComparison.OrdinalIgnoreCase) == true;

            private object Create(Dictionary<string, object> p)
            {
                var name = Get(p, "objectName");
                Names.Add(name);
                Names.Add(name + "Id");
                return new { objectName = name };
            }

            private object Add(Dictionary<string, object> p)
            {
                var attr = Get(p, "attributeName");
                return new { attributeName = attr, attributeCreated = Names.Add(attr) };
            }

            private static string Get(Dictionary<string, object> p, string k) => p.TryGetValue(k, out var v) ? v?.ToString() : null;
            public IEnumerable<string> GetAvailableToolNames() => new[] { "create_object", "add_transaction_attribute",
                "delete_object", "check_object_exists", "add_rule" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName)
                => toolName == InternalToolNames.BuildTransaction ? new BuildTransactionTool() : null;
        }

        private static ToolCallEntry A(string tool, params (string k, object v)[] ps)
            => new ToolCallEntry { Tool = tool, Parameters = ps.ToDictionary(x => x.k, x => x.v) };

        private static ToolCallEntry CreateTrn(string n) => A("create_object", ("objectName", n), ("objectType", "Transaction"), ("description", "d"));
        private static ToolCallEntry AddAttr(string trn, string attr, int level = 0) => A("add_transaction_attribute",
            ("objectName", trn), ("objectType", "Transaction"), ("attributeName", attr), ("dataType", "VarChar"),
            ("description", "d"), ("columnTitle", "t"), ("levelIndex", level));
        private static ToolCallEntry Rule(string obj) => A("add_rule", ("objectName", obj), ("objectType", "Transaction"), ("rule", "r;"));

        [Test]
        public void Agrupa_CreacionConSusAtributos_HastaLaPrimeraAccionDistinta()
        {
            var plan = new List<ToolCallEntry> { CreateTrn("Cliente"), AddAttr("Cliente", "A"), AddAttr("cliente", "B"), Rule("Cliente"), AddAttr("Cliente", "C") };
            // La regla entra en el lote; el atributo posterior a ella lo corta.
            Assert.That(TransactionBatch.Length(plan, 0), Is.EqualTo(4));
            Assert.That(TransactionBatch.Length(plan, 3), Is.EqualTo(1));
            Assert.That(TransactionBatch.Length(plan, 4), Is.EqualTo(1));
        }

        [Test]
        public void NoAgrupa_OtraTransaccion_NiAtributoRepetido()
        {
            Assert.That(TransactionBatch.Length(new[] { AddAttr("Uno", "A"), AddAttr("Dos", "B") }, 0), Is.EqualTo(1));
            Assert.That(TransactionBatch.Length(new[] { AddAttr("Uno", "A"), AddAttr("Uno", "B", 1) }, 0), Is.EqualTo(2));
            Assert.That(TransactionBatch.Length(new[] { AddAttr("Uno", "A"), AddAttr("Uno", "A") }, 0), Is.EqualTo(1));
            Assert.That(TransactionBatch.Length(new[] { AddAttr("Uno", "A"), AddAttr("Uno", "B") }, 0), Is.EqualTo(2));
        }

        [Test]
        public void Ejecucion_UsaUnSoloGuardado_YElDeshacerEquivale()
        {
            var kb = new BatchKb();
            var rollback = new RollbackManager();
            var r = new ExecutionEngine(kb, rollback).Execute(Session, new List<ToolCallEntry>
                { CreateTrn("Cliente"), AddAttr("Cliente", "ClienteNombre"), AddAttr("Cliente", "ClienteCorreo") });

            Assert.That(r.Success, Is.True, r.Error);
            Assert.That(r.ExecutedTools, Is.EqualTo(new[] { "create_object", "add_transaction_attribute", "add_transaction_attribute" }));
            Assert.That(kb.Calls.Count(c => c == "build_transaction"), Is.EqualTo(1));
            Assert.That(kb.Calls, Does.Not.Contain("create_object"));

            rollback.RollbackAll(Session, kb);
            Assert.That(kb.Names, Is.Empty);
        }

        [Test]
        public void Ejecucion_SiElLoteFalla_VaUnaPorUnaYSenalaLaQueFalla()
        {
            var kb = new BatchKb { FailAttributeSuffix = "Correo" };
            var r = new ExecutionEngine(kb, new RollbackManager()).Execute(Session, new List<ToolCallEntry>
                { CreateTrn("Cliente"), AddAttr("Cliente", "ClienteNombre"), AddAttr("Cliente", "ClienteCorreo") });

            Assert.That(r.Success, Is.False);
            Assert.That(r.FailedTool, Is.EqualTo("add_transaction_attribute"));
            Assert.That(r.Error, Is.EqualTo("falla simulada"));
            Assert.That(r.ExecutedTools, Is.EqualTo(new[] { "create_object", "add_transaction_attribute" }));
            Assert.That(kb.Calls.Count(c => c == "build_transaction"), Is.EqualTo(1), "el lote no se reintenta");
            Assert.That(kb.Names, Is.Empty);
        }

        [Test]
        public void Ejecucion_LoteFallidoYAccionesBien_ElDeshacerNoDejaAtributos()
        {
            var kb = new BatchKb { FailBatch = true };
            var rollback = new RollbackManager();
            var r = new ExecutionEngine(kb, rollback).Execute(Session, new List<ToolCallEntry>
                { CreateTrn("Cliente"), AddAttr("Cliente", "ClienteNombre") });

            Assert.That(r.Success, Is.True, r.Error);
            rollback.RollbackAll(Session, kb);
            Assert.That(kb.Names, Is.Empty);
        }

        [Test]
        public void DryRun_UsaElLoteYNoDejaTemporales()
        {
            var kb = new BatchKb();
            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
                { CreateTrn("Cliente"), AddAttr("Cliente", "ClienteNombre"), AddAttr("Cliente", "ClienteCorreo") });

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(kb.Calls.Count(c => c == "build_transaction"), Is.EqualTo(1));
            Assert.That(kb.Calls, Does.Not.Contain("create_object"));
            Assert.That(kb.Names.Where(n => n.StartsWith("GxBTmp_", StringComparison.OrdinalIgnoreCase)), Is.Empty);
        }

        [Test]
        public void DryRun_SiElLoteFalla_ReportaElErrorDeLaAccion()
        {
            var kb = new BatchKb { FailAttributeSuffix = "Correo" };
            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
                { CreateTrn("Cliente"), AddAttr("Cliente", "ClienteNombre"), AddAttr("Cliente", "ClienteCorreo") });

            Assert.That(r.Executable, Is.False);
            Assert.That(string.Join(" ", r.Errores), Does.Contain("Transaction:Cliente: falla simulada"));
            Assert.That(kb.Calls, Does.Contain("create_object"));
        }
    }
}
