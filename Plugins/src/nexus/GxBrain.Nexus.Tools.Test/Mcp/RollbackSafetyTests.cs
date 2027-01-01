using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// El rollback nunca toca lo que ya existía, informa lo no reversible, se limita a su corrida de fases y
    /// solo reintenta errores transitorios.
    /// </summary>
    [TestFixture]
    public class RollbackSafetyTests
    {
        private static readonly SessionContext Session = new SessionContext("test-safety", "Data Source=test");

        private sealed class FakeTools : IGxToolsWrapper
        {
            public readonly List<(string tool, Dictionary<string, object> pars)> Calls
                = new List<(string, Dictionary<string, object>)>();
            public readonly HashSet<string> Existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public Func<string, Dictionary<string, object>, ToolResult> Handler;

            public ToolResult Invoke(string toolName, Dictionary<string, object> p, SessionContext session)
            {
                Calls.Add((toolName, new Dictionary<string, object>(p)));
                var custom = Handler?.Invoke(toolName, p);
                if (custom != null) return custom;
                if (toolName == "check_object_exists")
                    return ToolResult.Ok(new { exists = Existing.Contains(p["objectName"]?.ToString()) });
                return ToolResult.Ok(new { ok = true });
            }

            public int Count(string tool) => Calls.Count(c => c.tool == tool);
            public IEnumerable<string> GetAvailableToolNames() => new string[0];
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;
        }

        private static ToolCallEntry A(string tool, params (string k, object v)[] ps)
            => new ToolCallEntry { Tool = tool, Parameters = ps.ToDictionary(x => x.k, x => x.v) };

        private static ToolCallEntry Obj(string tool, string name, params (string k, object v)[] extra)
        {
            var a = A(tool, ("objectName", name), ("objectType", "Procedure"));
            foreach (var (k, v) in extra) a.Parameters[k] = v;
            return a;
        }

        private static ToolResult Fail(string tool, string target, string error = "falla simulada")
            => tool == target ? ToolResult.Fail(error) : null;

        private static ExecuteResult Run(FakeTools tools, params ToolCallEntry[] actions)
            => new ExecutionEngine(tools, new RollbackManager()).Execute(Session, actions);

        [Test]
        public void CreateObject_SobreExistente_NoLoBorra()
        {
            var tools = new FakeTools { Handler = (t, p) => Fail(t, "create_object") };
            tools.Existing.Add("Uno");
            Run(tools, Obj("create_object", "Uno"));
            Assert.That(tools.Count("delete_object"), Is.Zero);
        }

        [Test]
        public void AddVariable_Existente_NoLaQuita()
        {
            var tools = new FakeTools
            {
                Handler = (t, p) => t == "get_variables_part"
                    ? ToolResult.Ok(new { variables = new[] { new { name = "Total" } } })
                    : Fail(t, "add_variable")
            };
            Run(tools, Obj("add_variable", "Uno", ("variableName", "Total")));
            Assert.That(tools.Count("remove_variable"), Is.Zero);
        }

        [Test]
        public void SetPartContent_SinPoderLeer_NoVaciaLaPartYLoInforma()
        {
            var tools = new FakeTools
            {
                Handler = (t, p) => t == "get_part_content" ? ToolResult.Fail("sin lectura") : Fail(t, "add_menu_option")
            };
            var r = Run(tools,
                Obj("set_part_content", "Uno", ("partName", "DocumentationPart"), ("content", "nuevo")),
                Obj("add_menu_option", "Uno"));

            Assert.That(tools.Count("set_part_content"), Is.EqualTo(1), "no debe restaurar a vacío");
            Assert.That(r.RolledBack, Is.False);
            Assert.That(r.Error, Does.Contain("set_part_content").And.Contain("no es reversible"));
        }

        [Test]
        public void SetPartContent_Documentacion_RestauraLoAnterior()
        {
            var tools = new FakeTools
            {
                Handler = (t, p) => t == "get_part_content"
                    ? ToolResult.Ok(new { content = "antes" }) : Fail(t, "add_menu_option")
            };
            Run(tools,
                Obj("set_part_content", "Uno", ("partName", "DocumentationPart"), ("content", "nuevo")),
                Obj("add_menu_option", "Uno"));

            Assert.That(tools.Calls.Last(c => c.tool == "set_part_content").pars["content"], Is.EqualTo("antes"));
        }

        [TestCase(false, false)]
        [TestCase(true, true)]
        public void Rename_SinOrigenOConDestinoOcupado_NoRegistraDeshacer(bool sourceExists, bool targetExists)
        {
            var tools = new FakeTools { Handler = (t, p) => Fail(t, "rename_object") };
            if (sourceExists) tools.Existing.Add("A");
            if (targetExists) tools.Existing.Add("B");
            Run(tools, Obj("rename_object", "A", ("newObjectName", "B")));
            Assert.That(tools.Calls.Count(c => c.tool == "rename_object"), Is.EqualTo(1));
        }

        [Test]
        public void DeleteObject_Fallido_NoRestaura()
        {
            var tools = new FakeTools { Handler = (t, p) => Fail(t, "delete_object") };
            Run(tools, Obj("delete_object", "Uno"));
            Assert.That(tools.Count("restore_object"), Is.Zero);
        }

        [Test]
        public void DeleteObject_Exitoso_SeRestauraSiLuegoFallaElPlan()
        {
            var tools = new FakeTools { Handler = (t, p) => t == "delete_object"
                ? ToolResult.Ok(new { deleted = "Procedure:Uno", recycled = true })
                : Fail(t, "add_menu_option") };
            Run(tools, Obj("delete_object", "Uno"), Obj("add_menu_option", "Dos"));
            Assert.That(tools.Count("restore_object"), Is.EqualTo(1));
        }

        [Test]
        public void DeleteObject_SinCopiaEnPapelera_NoRestaura()
        {
            var tools = new FakeTools { Handler = (t, p) => t == "delete_object"
                ? ToolResult.Ok(new { deleted = "Procedure:Uno", recycled = false })
                : Fail(t, "add_menu_option") };
            Run(tools, Obj("delete_object", "Uno"), Obj("add_menu_option", "Dos"));
            Assert.That(tools.Count("restore_object"), Is.Zero);
        }

        [Test]
        public void AccionSinInversa_SeListaEnVezDeDarTodoPorRevertido()
        {
            var tools = new FakeTools { Handler = (t, p) => Fail(t, "add_menu_option") };
            var r = Run(tools, Obj("set_webform_content", "Pantalla"), Obj("add_menu_option", "Menu"));

            Assert.That(r.RolledBack, Is.False);
            Assert.That(r.Error, Does.Contain("set_webform_content Procedure:Pantalla"));
        }

        [Test]
        public void AccionSinInversa_SobreObjetoCreadoPorElPlan_QuedaRevertidaAlBorrarlo()
        {
            var tools = new FakeTools { Handler = (t, p) => Fail(t, "add_menu_option") };
            var r = Run(tools, Obj("create_object", "Uno"), Obj("set_webform_content", "Uno"), Obj("add_menu_option", "Uno"));
            Assert.That(r.RolledBack, Is.True, r.Error);
        }

        private static ToolCallEntry AddLevel(string trn) => A("add_transaction_level",
            ("objectName", trn), ("objectType", "Transaction"), ("levelName", "Linea"),
            ("keyAttributeName", "LineaId"), ("description", "d"), ("rollback", true));

        [Test]
        public void AddTransactionLevel_EnTransaccionExistente_QuitaElNivel()
        {
            var tools = new FakeTools
            {
                Handler = (t, p) => t == "add_transaction_level" && p.ContainsKey("checkOnly")
                    ? ToolResult.Ok(new { present = false }) : Fail(t, "add_menu_option")
            };
            tools.Existing.Add("Factura");
            Run(tools, AddLevel("Factura"), Obj("add_menu_option", "Menu"));

            var calls = tools.Calls.Where(c => c.tool == "add_transaction_level" && !c.pars.ContainsKey("checkOnly")).ToList();
            Assert.That(calls, Has.Count.EqualTo(2));
            Assert.That(calls[0].pars.ContainsKey("rollback"), Is.False, "el plan no puede pedir el rollback");
            Assert.That(calls[1].pars["rollback"], Is.EqualTo(true));
        }

        [TestCase("Error de validación en la regla", 1)]
        [TestCase("Timeout expired", 2)]
        public void Reintento_SoloAnteErrorTransitorio(string error, int attempts)
        {
            var tools = new FakeTools { Handler = (t, p) => Fail(t, "add_menu_option", error) };
            Run(tools, Obj("add_menu_option", "Menu"));
            // La llamada de captura del deshacer (captureState) no escribe: no cuenta como intento de escritura.
            Assert.That(tools.Calls.Count(c => c.tool == "add_menu_option" && !c.pars.ContainsKey("captureState")),
                Is.EqualTo(attempts));
        }

        [Test]
        public void AbortarFases_NoDeshaceLoEscritoFueraDelPlan()
        {
            var tools = new FakeTools();
            var rollback = new RollbackManager();
            var engine = new ExecutionEngine(tools, rollback);
            var phases = new PhaseOrchestrator(rollback);
            phases.StartPhases(new List<PhaseDefinition>
                { new PhaseDefinition { Number = 1, Description = "F1", ObjectNames = new List<string> { "DelPlan" } } });

            engine.Execute(Session, new[] { Obj("create_object", "DelPlan") });
            engine.ExecuteOutsidePlan(Session, new[] { Obj("create_object", "DeAgente") });
            phases.RollbackAllPhases(Session, tools);

            var deleted = tools.Calls.Where(c => c.tool == "delete_object").Select(c => c.pars["objectName"]).ToList();
            Assert.That(deleted, Is.EqualTo(new object[] { "DelPlan" }));
            Assert.That(rollback.Count, Is.EqualTo(1));
        }

        [Test]
        public void AbortarFases_ReintentaLoQueAntesNoSePudoDeshacer()
        {
            bool blocked = true;
            var tools = new FakeTools();
            tools.Handler = (t, p) =>
            {
                if (t == "create_object") tools.Existing.Add("Uno");
                return t == "delete_object" && blocked ? ToolResult.Fail("en uso") : Fail(t, "add_menu_option");
            };
            var rollback = new RollbackManager();
            var phases = new PhaseOrchestrator(rollback);
            phases.StartPhases(new List<PhaseDefinition>
                { new PhaseDefinition { Number = 1, Description = "F1", ObjectNames = new List<string> { "Uno" } } });
            var r = new ExecutionEngine(tools, rollback).Execute(Session,
                new[] { Obj("create_object", "Uno"), Obj("add_menu_option", "Menu") });
            Assert.That(r.RolledBack, Is.False);

            blocked = false;
            int undone = phases.RollbackAllPhases(Session, tools, out var failed);

            Assert.That(undone, Is.EqualTo(1));
            Assert.That(failed, Is.Empty);
        }
    }
}
