using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Tools.Tools.Transaction;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>Reglas y eventos dentro del guardado conjunto, y medición de fases del guardado.</summary>
    [TestFixture]
    public class TransactionBatchRulesEventsTests
    {
        private sealed class RecordingTools : IGxToolsWrapper
        {
            public List<string> Calls { get; } = new List<string>();
            public bool BatchFails { get; set; }

            public IKbTool GetTool(string name)
                => name == InternalToolNames.BuildTransaction ? new BuildTransactionTool() : null;
            public IEnumerable<string> GetAvailableToolNames() => new string[0];
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;

            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            {
                Calls.Add(toolName);
                if (toolName == InternalToolNames.BuildTransaction)
                {
                    if (BatchFails) return ToolResult.Fail("rechazado");
                    var results = ((IList<ToolCallEntry>)parameters["actions"]).Select(a => (object)new { a.Tool }).ToList();
                    return ToolResult.Ok(new TransactionBatchResult { Results = results });
                }
                return ToolResult.Ok(new { });
            }
        }

        private sealed class Scope : IDisposable
        {
            public int Closed;
            public void Dispose() => Closed++;
        }

        private static ToolCallEntry Action(string tool, params string[] pairs)
        {
            var p = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) p[pairs[i]] = pairs[i + 1];
            return new ToolCallEntry { Tool = tool, Parameters = p };
        }

        private static ToolCallEntry Create()
            => Action("create_object", "objectName", "Uno", "objectType", "Transaction", "description", "d");

        private static ToolCallEntry Attr(string name)
            => Action("add_transaction_attribute", "objectName", "Uno", "objectType", "Transaction",
                "attributeName", name, "dataType", "Numeric");

        private static ToolCallEntry Rule(string obj = "Uno")
            => Action("add_rule", "objectName", obj, "rule", "Msg('x');");

        private static ToolCallEntry Event()
            => Action("add_event", "objectName", "Uno", "objectType", "Transaction", "eventName", "Start", "eventCode", "x");

        private static ToolCallEntry SetPart(string part)
            => Action("set_part_content", "objectName", "Uno", "objectType", "Transaction", "partName", part, "content", "x");

        [Test]
        public void Length_IncluyeReglasYEventosQueSiguenALaTransaccion()
        {
            var plan = new[] { Create(), Attr("A"), Rule(), Event(), SetPart("RulesPart"), SetPart("EventsPart") };

            Assert.That(TransactionBatch.Length(plan, 0), Is.EqualTo(plan.Length));
            Assert.That(TransactionBatch.Length(new[] { Create(), Rule() }, 0), Is.EqualTo(2));
        }

        [Test]
        public void Length_SeCortaConOtroObjetoOtraPartOUnAtributoPosterior()
        {
            Assert.That(TransactionBatch.Length(new[] { Create(), Rule("Dos") }, 0), Is.EqualTo(1));
            Assert.That(TransactionBatch.Length(new[] { Create(), SetPart("SourcePart") }, 0), Is.EqualTo(1));
            Assert.That(TransactionBatch.Length(new[] { Create(), Rule(), Attr("A") }, 0), Is.EqualTo(2));
            // Una regla sola no inicia un lote.
            Assert.That(TransactionBatch.Length(new[] { Rule(), Event() }, 0), Is.EqualTo(1));
        }

        [Test]
        public void Execute_ReglasYEventosVanEnElMismoGuardadoYDentroDeLaOperacionPorLotes()
        {
            var tools = new RecordingTools();
            var rollback = new RollbackManager();
            var scope = new Scope();
            var engine = new ExecutionEngine(tools, rollback, batchScope: () => scope);

            var result = engine.Execute(new SessionContext("kb", "conn"), new[] { Create(), Attr("A"), Rule(), Event() });

            Assert.That(result.Success, Is.True);
            Assert.That(result.ExecutedTools, Is.EqualTo(new[] { "create_object", "add_transaction_attribute", "add_rule", "add_event" }));
            Assert.That(result.ResultData.Count, Is.EqualTo(4));
            Assert.That(tools.Calls.Count(c => c == InternalToolNames.BuildTransaction), Is.EqualTo(1));
            Assert.That(tools.Calls, Has.No.Member("add_rule"));
            Assert.That(scope.Closed, Is.EqualTo(1));
        }

        [Test]
        public void Execute_SiElLoteFallaEjecutaReglasYEventosUnaPorUna()
        {
            var tools = new RecordingTools { BatchFails = true };
            var engine = new ExecutionEngine(tools, new RollbackManager(), batchScope: () => null);

            var result = engine.Execute(new SessionContext("kb", "conn"), new[] { Create(), Attr("A"), Rule(), Event() });

            Assert.That(result.Success, Is.True);
            Assert.That(tools.Calls.Where(c => c == "add_rule" || c == "add_event"), Is.EqualTo(new[] { "add_rule", "add_event" }));
        }

        [Test]
        public void SaveTiming_MideCadaObjetoPorSeparadoYNoEscribeConElLogApagado()
        {
            var lines = new List<string>();
            var enabled = true;
            var recorder = new SaveTimingRecorder(() => enabled, lines.Add);
            var outer = new object();
            var inner = new object();

            recorder.Before(outer, () => "Transaction:Uno");
            recorder.Before(inner, () => "Table:Uno");
            recorder.Saving(inner, () => "Table:Uno");
            recorder.After(inner, () => "Table:Uno");
            recorder.Saving(outer, () => "Transaction:Uno");
            recorder.After(outer, () => "Transaction:Uno");

            Assert.That(lines.Count, Is.EqualTo(6));
            Assert.That(lines[0], Does.StartWith("[Perf] sdk-save obj=Table:Uno fase=antes-de-saving ms="));
            Assert.That(lines[5], Does.StartWith("[Perf] sdk-save obj=Transaction:Uno fase=total ms="));

            enabled = false;
            recorder.Before(outer, () => "x");
            recorder.After(outer, () => "x");
            Assert.That(lines.Count, Is.EqualTo(6));
        }
    }
}
