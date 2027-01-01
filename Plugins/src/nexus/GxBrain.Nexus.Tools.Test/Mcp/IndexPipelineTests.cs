using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Mcp.Diff;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Sentinel.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Índices en el flujo de escritura: el DryRun solo valida (antes creaba y borraba índices reales) y la
    /// ejecución se puede deshacer.
    /// </summary>
    [TestFixture]
    public class IndexPipelineTests
    {
        private const string ToolName = "table_manage_index";
        private static readonly SessionContext Session = new SessionContext("test-index", "Data Source=test");

        private sealed class FakeTools : IGxToolsWrapper
        {
            public readonly List<(string tool, Dictionary<string, object> pars)> Calls = new List<(string, Dictionary<string, object>)>();
            public Func<string, Dictionary<string, object>, ToolResult> Respond = (t, p) => null;

            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            {
                Calls.Add((toolName, new Dictionary<string, object>(parameters)));
                return Respond(toolName, parameters) ?? ToolResult.Ok(new { ok = true });
            }
            public IEnumerable<string> GetAvailableToolNames() => new List<string> { ToolName, "create_object", "add_rule" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;

            public List<Dictionary<string, object>> IndexCalls => Calls.Where(c => c.tool == ToolName).Select(c => c.pars).ToList();
            public List<Dictionary<string, object>> IndexWrites => IndexCalls
                .Where(p => (string)p["action"] != "list" && !(p.TryGetValue("validateOnly", out var v) && Equals(v, true))).ToList();
        }

        private static ToolCallEntry Index(string action, string name, string columns = null, object level = null)
        {
            var p = new Dictionary<string, object>
                { { "objectName", "Moneda" }, { "objectType", "Transaction" }, { "action", action }, { "indexName", name } };
            if (columns != null) p["columns"] = columns;
            if (level != null) p["levelIndex"] = level;
            return new ToolCallEntry { Tool = ToolName, Parameters = p };
        }

        private static ToolCallEntry Tool(string tool) => new ToolCallEntry
        {
            Tool = tool,
            Parameters = new Dictionary<string, object>
                { { "objectName", "Moneda" }, { "objectType", "Transaction" }, { "description", "Moneda" }, { "rule", "x" } }
        };

        private static ToolResult IndexList(string type = "Unique", string[] descending = null) => ToolResult.Ok(new
        {
            tableName = "Moneda",
            indexes = new[] { new { name = "UMONEDAISO", indexType = type, members = new[] { "MonedaISO", "MonedaId" }, descending = descending ?? new string[0] } }
        });

        // ── DryRun ────────────────────────────────────────────────────────────

        [Test]
        public void DryRun_NuncaEscribeIndices()
        {
            var tools = new FakeTools();
            var r = new DryRunEngine(tools).ValidateStrong(Session, new List<ToolCallEntry>
                { Tool("create_object"), Index("create", "UMONEDAISO", "MonedaISO") });

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(tools.IndexCalls, Has.Count.EqualTo(1));
            Assert.That(tools.IndexWrites, Is.Empty);
        }

        [Test]
        public void DryRun_Drop_CompruebaElObjetoReal_SinBorrar()
        {
            var tools = new FakeTools();
            new DryRunEngine(tools).ValidateStrong(Session, new List<ToolCallEntry> { Index("drop", "UMONEDAISO") });

            Assert.That(tools.IndexWrites, Is.Empty);
            Assert.That(tools.IndexCalls.Single()["objectName"], Is.EqualTo("Moneda"));
        }

        [Test]
        public void DryRun_ErrorDeLaTool_RechazaElPlan()
        {
            var tools = new FakeTools { Respond = (t, p) => t == ToolName ? ToolResult.Fail("Ya existe un índice") : null };
            var r = new DryRunEngine(tools).ValidateStrong(Session, new List<ToolCallEntry>
                { Tool("create_object"), Index("create", "UMONEDAISO", "MonedaISO") });

            Assert.That(r.Executable, Is.False);
            Assert.That(string.Join(" ", r.Errores), Does.Contain("Ya existe un índice"));
        }

        [Test]
        public void DryRun_ReemplazarUnIndice_AvisaQueElNombreQuedaLibre()
        {
            var tools = new FakeTools();
            var r = new DryRunEngine(tools).ValidateStrong(Session, new List<ToolCallEntry>
                { Index("drop", "UMONEDAISO"), Index("create", "UMONEDAISO", "MonedaISO") });

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(tools.IndexWrites, Is.Empty);
            Assert.That(tools.IndexCalls.Last()["replacesDropped"], Is.EqualTo(true));
        }

        [Test]
        public void DryRun_MismoIndiceDosVeces_Rechaza()
        {
            var r = new DryRunEngine(new FakeTools()).ValidateStrong(Session, new List<ToolCallEntry>
                { Tool("create_object"), Index("create", "UMONEDAISO", "MonedaISO"), Index("create", "umonedaiso", "MonedaId") });

            Assert.That(r.Executable, Is.False);
            Assert.That(string.Join(" ", r.Errores), Does.Contain("dos veces"));
        }

        // ── Rollback ──────────────────────────────────────────────────────────

        private static FakeTools FailingRule(Func<Dictionary<string, object>, ToolResult> index = null) => new FakeTools
        {
            Respond = (t, p) => t == "add_rule" ? ToolResult.Fail("fallo simulado") : t == ToolName ? index?.Invoke(p) : null
        };

        [Test]
        public void Rollback_Create_BorraElIndiceEnLaMismaTablaYNivel()
        {
            var tools = FailingRule();
            var r = new ExecutionEngine(tools, new RollbackManager()).Execute(Session,
                new List<ToolCallEntry> { Index("create", "UMONEDAISO", "MonedaISO", 1), Tool("add_rule") });

            Assert.That(r.RolledBack, Is.True);
            var undo = tools.IndexWrites.Last();
            Assert.That(undo["action"], Is.EqualTo("drop"));
            Assert.That(undo["indexName"], Is.EqualTo("UMONEDAISO"));
            Assert.That(undo["levelIndex"], Is.EqualTo(1));
        }

        [Test]
        public void Rollback_CreateDeUnIndiceQueYaExistia_NoLoBorra()
        {
            var tools = FailingRule(p => ToolResult.Fail("Ya existe un índice"));
            new ExecutionEngine(tools, new RollbackManager()).Execute(Session,
                new List<ToolCallEntry> { Index("create", "UMONEDAISO", "MonedaISO") });

            Assert.That(tools.IndexCalls.Any(p => (string)p["action"] == "drop"), Is.False);
        }

        [TestCase("Unique", true)]
        [TestCase("Duplicate", false)]
        public void Rollback_Drop_VuelveACrearloConSuDefinicion(string type, bool unique)
        {
            var tools = FailingRule(p => (string)p["action"] == "list" ? IndexList(type) : null);
            new ExecutionEngine(tools, new RollbackManager()).Execute(Session,
                new List<ToolCallEntry> { Index("drop", "umonedaiso"), Tool("add_rule") });

            var undo = tools.IndexWrites.Last();
            Assert.That(undo["action"], Is.EqualTo("create"));
            Assert.That(undo["columns"], Is.EqualTo("MonedaISO,MonedaId"));
            Assert.That(undo["isUnique"], Is.EqualTo(unique));
        }

        [Test]
        public void Rollback_DropConColumnaDescendente_NoRecreaUnIndiceDistinto()
        {
            var tools = FailingRule(p => (string)p["action"] == "list" ? IndexList(descending: new[] { "MonedaId" }) : null);
            new ExecutionEngine(tools, new RollbackManager()).Execute(Session,
                new List<ToolCallEntry> { Index("drop", "UMONEDAISO"), Tool("add_rule") });

            Assert.That(tools.IndexCalls.Any(p => (string)p["action"] == "create"), Is.False);
        }

        // ── Diff ──────────────────────────────────────────────────────────────

        [Test]
        public void Diff_MuestraLosIndicesActualesDelNivelPedido()
        {
            var tools = new FakeTools { Respond = (t, p) => IndexList() };
            var diff = new DiffBuilder(tools).Build(Session,
                new List<ToolCallEntry> { Index("create", "UOTRO", "MonedaId", 1) }).Single();

            Assert.That(diff.ContentBefore, Does.Contain("UMONEDAISO"));
            Assert.That(diff.ContentAfter, Does.Contain("UMONEDAISO").And.Contain("UOTRO"));
            Assert.That(tools.IndexCalls.Single()["levelIndex"].ToString(), Is.EqualTo("1"));
        }
    }
}
