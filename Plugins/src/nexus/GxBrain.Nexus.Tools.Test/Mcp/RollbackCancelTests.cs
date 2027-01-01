using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Rollback: reintentos y conteo, lo que no se pudo deshacer, orden de las entradas diferidas y
    /// cancelación de una ejecución en curso.
    /// </summary>
    [TestFixture]
    public class RollbackCancelTests
    {
        private static readonly SessionContext Session = new SessionContext("test-cancel", "Data Source=test");

        private sealed class FakeTools : IGxToolsWrapper
        {
            public readonly List<string> Calls = new List<string>();
            public Func<string, Dictionary<string, object>, ToolResult> Handler;

            public ToolResult Invoke(string toolName, Dictionary<string, object> p, SessionContext session)
            {
                var name = p.TryGetValue("objectName", out var n) ? n : (p.TryGetValue("groupName", out var g) ? g : null);
                lock (Calls) Calls.Add(toolName + ":" + name);
                return Handler?.Invoke(toolName, p)
                    ?? (toolName == "check_object_exists" ? ToolResult.Ok(new { exists = false }) : ToolResult.Ok(new { ok = true }));
            }

            public IEnumerable<string> GetAvailableToolNames() => new string[0];
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;
        }

        private static RollbackEntry Entry(string tool, string name, bool deferred = false) => new RollbackEntry
        {
            Tool = tool,
            Deferred = deferred,
            Description = "undo " + name,
            Parameters = new Dictionary<string, object> { { "objectName", name } }
        };

        private static ToolCallEntry Action(string tool, params (string k, object v)[] ps)
            => new ToolCallEntry { Tool = tool, Parameters = ps.ToDictionary(x => x.k, x => x.v) };

        [Test]
        public void Undo_EntradaQueFallaHastaQueOtraAvanza_SeReintentaYCuenta()
        {
            bool dependencyRemoved = false;
            var tools = new FakeTools();
            tools.Handler = (tool, p) =>
            {
                if (tool == "remove_variable") { dependencyRemoved = true; return null; }
                return dependencyRemoved ? null : ToolResult.Fail("en uso");
            };
            var rollback = new RollbackManager();
            rollback.Push(Entry("remove_variable", "B"));
            rollback.Push(Entry("restore_object", "A"));   // se deshace primero y falla

            int count = rollback.RollbackToCheckpoint(0, Session, tools, out var failed);

            Assert.That(count, Is.EqualTo(2));
            Assert.That(failed, Is.Empty);
        }

        [Test]
        public void Undo_LoQueNoSePuedeDeshacer_NoCuentaYSeInforma()
        {
            var tools = new FakeTools { Handler = (tool, p) => tool == "restore_object" ? ToolResult.Fail("no hay copia") : null };
            var rollback = new RollbackManager();
            rollback.Push(Entry("restore_object", "A"));
            rollback.Push(Entry("remove_variable", "B"));

            int count = rollback.RollbackToCheckpoint(0, Session, tools, out var failed);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(failed.Single(), Does.Contain("undo A").And.Contain("no hay copia"));
            Assert.That(rollback.Count, Is.Zero);
        }

        [Test]
        public void Undo_CreateSubtypeGroup_SeDeshaceDespuesDeLasEntradasNormales()
        {
            var tools = new FakeTools();
            var rollback = new RollbackManager();
            var engine = new ExecutionEngine(tools, rollback);
            var result = engine.Execute(Session, new List<ToolCallEntry>
            {
                Action("create_subtype_group", ("groupName", "Rol"), ("subtypes", "RolUsuarioId:UsuarioId")),
                Action("create_object", ("objectName", "Cliente"), ("objectType", "Procedure"))
            });
            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(rollback.Peek().Single(e => e.Tool == "create_subtype_group").Deferred, Is.True);
            tools.Calls.Clear();

            rollback.RollbackAll(Session, tools);

            Assert.That(tools.Calls, Is.EqualTo(new[] { "delete_object:Cliente", "create_subtype_group:Rol" }));
        }

        [Test]
        public void Cancelar_DetieneLaEjecucionEntreAccionesYDeshaceLoHecho()
        {
            var rollback = new RollbackManager();
            var tools = new FakeTools();
            var started = new ManualResetEventSlim(false);
            tools.Handler = (tool, p) =>
            {
                if (tool != "create_object") return null;
                started.Set();
                // La acción en curso termina recién cuando la cancelación ya fue pedida.
                SpinWait.SpinUntil(() => rollback.CancelRequested, TimeSpan.FromSeconds(10));
                return null;
            };
            var engine = new ExecutionEngine(tools, rollback);
            var execution = Task.Run(() => engine.Execute(Session, new List<ToolCallEntry>
            {
                Action("create_object", ("objectName", "Uno"), ("objectType", "Procedure")),
                Action("create_object", ("objectName", "Dos"), ("objectType", "Procedure"))
            }));
            Assert.That(started.Wait(TimeSpan.FromSeconds(10)), Is.True);

            int undone = rollback.CancelAndRollbackTo(0, Session, tools, out var failed);
            var result = execution.Result;

            Assert.That(result.Success, Is.False);
            Assert.That(tools.Calls, Does.Not.Contain("create_object:Dos"));
            Assert.That(tools.Calls.Last(), Is.EqualTo("delete_object:Uno"));
            Assert.That(undone, Is.EqualTo(1));
            Assert.That(failed, Is.Empty);
            Assert.That(rollback.CancelRequested, Is.False);
        }

        [Test]
        public void HiloQueNoPuedeBloquearse_ConElCandadoTomado_NoEjecuta()
        {
            var rollback = new RollbackManager();
            var tools = new FakeTools();
            var engine = new ExecutionEngine(tools, rollback, null, () => true);
            ExecuteResult result;
            lock (rollback.SyncRoot)
                result = Task.Run(() => engine.Execute(Session, new List<ToolCallEntry>
                    { Action("create_object", ("objectName", "Uno"), ("objectType", "Procedure")) })).Result;

            Assert.That(result.Success, Is.False);
            Assert.That(tools.Calls, Is.Empty);
        }
    }
}
