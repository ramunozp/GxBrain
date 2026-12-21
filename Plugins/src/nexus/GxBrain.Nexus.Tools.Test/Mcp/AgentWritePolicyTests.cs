using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Agents;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    // Issue #5: AgentWritePolicy es la única fuente de verdad de qué puede escribir un agente.
    // La política es lógica pura (no toca el SDK de GeneXus), por eso se prueba sin el IDE.
    [TestFixture]
    public class AgentWritePolicyTests
    {
        private static AgentWriteContext Ctx(bool commented = true)
            => new AgentWriteContext("revisor", "Procedure", "P_Impuesto", commented);

        private static Dictionary<string, object> Args(string name, string type = null)
        {
            var d = new Dictionary<string, object> { ["objectName"] = name };
            if (type != null) d["objectType"] = type;
            return d;
        }

        // ── Lectura ──
        [Test]
        public void Lectura_EsPermitida_AunSobreOtroObjeto()
        {
            var d = AgentWritePolicy.Evaluate("get_source_part", Args("OtroObjeto"), Ctx(), AgentToolKind.Read);
            Assert.IsTrue(d.Allowed, d.Reason);
        }

        // ── Tool no listada ──
        [Test]
        public void ToolDesconocida_EsRechazada()
        {
            var d = AgentWritePolicy.Evaluate("tool_inventada", Args("P_Impuesto"), Ctx(), AgentToolKind.Unknown);
            Assert.IsFalse(d.Allowed);
        }

        [TestCase("create_object")]
        [TestCase("delete_object")]
        [TestCase("rename_object")]
        [TestCase("import_xpz")]
        [TestCase("update_object_property")]
        public void EscrituraNoListada_EsRechazada_AunSobreElObjetoDisparador(string tool)
        {
            var d = AgentWritePolicy.Evaluate(tool, Args("P_Impuesto"), Ctx(), AgentToolKind.Write);
            Assert.IsFalse(d.Allowed, tool);
        }

        [TestCase("apply_plan")]
        [TestCase("propose_phases")]
        [TestCase("confirm_phases")]
        [TestCase("abort_phases")]
        [TestCase("generate_kb_report")]
        public void ToolSinteticaDelChat_EsRechazada(string tool)
        {
            var d = AgentWritePolicy.Evaluate(tool, new Dictionary<string, object>(), Ctx(), AgentToolKind.Unknown);
            Assert.IsFalse(d.Allowed, tool);
        }

        [TestCase("get_context")]
        [TestCase("validate_plan")]
        [TestCase("get_plan_status")]
        public void ToolSinteticaDePlanificacion_EsPermitida(string tool)
        {
            var d = AgentWritePolicy.Evaluate(tool, new Dictionary<string, object>(), Ctx(), AgentToolKind.Unknown);
            Assert.IsTrue(d.Allowed, d.Reason);
        }

        // ── Objeto disparador ──
        [Test]
        public void Escritura_EnElObjetoDisparador_EsPermitida()
        {
            var d = AgentWritePolicy.Evaluate("add_variable", Args("p_impuesto", "Procedure"), Ctx(), AgentToolKind.Write);
            Assert.IsTrue(d.Allowed, d.Reason);
        }

        [Test]
        public void Escritura_EnOtroObjeto_EsRechazada()
        {
            var d = AgentWritePolicy.Evaluate("add_variable", Args("OtroProc", "Procedure"), Ctx(), AgentToolKind.Write);
            Assert.IsFalse(d.Allowed);
        }

        [Test]
        public void Escritura_ConTipoDistinto_EsRechazada()
        {
            var d = AgentWritePolicy.Evaluate("add_variable", Args("P_Impuesto", "Transaction"), Ctx(), AgentToolKind.Write);
            Assert.IsFalse(d.Allowed);
        }

        [Test]
        public void Escritura_SinObjectName_EsRechazada()
        {
            var d = AgentWritePolicy.Evaluate("add_variable", new Dictionary<string, object>(), Ctx(), AgentToolKind.Write);
            Assert.IsFalse(d.Allowed);
        }

        [Test]
        public void RemoveTransactionAttribute_ConDeleteGlobal_EsRechazada()
        {
            var args = Args("P_Impuesto");
            args["deleteGlobal"] = "true";
            var d = AgentWritePolicy.Evaluate("remove_transaction_attribute", args, Ctx(), AgentToolKind.Write);
            Assert.IsFalse(d.Allowed);
        }

        // ── commented true/false ──
        [Test]
        public void Commented_EnVivo_PermiteHunks_PeroNoSetPartContent()
        {
            Assert.IsTrue(AgentWritePolicy.Evaluate("suggest_code_hunks", Args("P_Impuesto"), Ctx(true), AgentToolKind.Write).Allowed);
            Assert.IsFalse(AgentWritePolicy.Evaluate("set_part_content", Args("P_Impuesto"), Ctx(true), AgentToolKind.Write).Allowed);
        }

        [Test]
        public void NoCommented_EnVivo_PermiteSetPartContent_PeroNoHunks()
        {
            Assert.IsTrue(AgentWritePolicy.Evaluate("set_part_content", Args("P_Impuesto"), Ctx(false), AgentToolKind.Write).Allowed);
            Assert.IsFalse(AgentWritePolicy.Evaluate("suggest_code_hunks", Args("P_Impuesto"), Ctx(false), AgentToolKind.Write).Allowed);
        }

        [Test]
        public void AccionesFinales_Commented_PermitenSetPartContent_PorqueSeConvierteAComentario()
        {
            var d = AgentWritePolicy.Evaluate("set_part_content", Args("P_Impuesto"), Ctx(true), AgentToolKind.Write, AgentCallPath.FinalActions);
            Assert.IsTrue(d.Allowed, d.Reason);
        }

        // ── Revocación (/agent off) y fail-closed ──
        [Test]
        public void ContextoRevocado_RechazaTodo()
        {
            var ctx = Ctx();
            ctx.Revoke();
            Assert.IsFalse(AgentWritePolicy.Evaluate("get_source_part", Args("P_Impuesto"), ctx, AgentToolKind.Read).Allowed);
            Assert.IsFalse(AgentWritePolicy.Evaluate("add_variable", Args("P_Impuesto"), ctx, AgentToolKind.Write).Allowed);
        }

        [Test]
        public void SinContexto_FailClosed()
        {
            Assert.IsFalse(AgentWritePolicy.Evaluate("add_variable", Args("P_Impuesto"), null, AgentToolKind.Write).Allowed);
        }

        [Test]
        public void PrefijoGxbrain_SeNormaliza()
        {
            var d = AgentWritePolicy.Evaluate("gxbrain_add_variable", Args("P_Impuesto"), Ctx(), AgentToolKind.Write);
            Assert.IsTrue(d.Allowed, d.Reason);
        }

        // ── Acciones finales ──
        [Test]
        public void EvaluateActions_MarcaSoloLasQueSalenDePolitica()
        {
            var actions = new List<ToolCallEntry>
            {
                new ToolCallEntry { Tool = "add_variable", Parameters = Args("P_Impuesto") },
                new ToolCallEntry { Tool = "add_variable", Parameters = Args("Otro") },
                new ToolCallEntry { Tool = "create_object", Parameters = Args("Nuevo") },
            };
            var res = AgentWritePolicy.EvaluateActions(actions, Ctx(), n => AgentToolKind.Write);
            Assert.AreEqual(new[] { true, false, false }, res.Select(r => r.decision.Allowed).ToArray());
        }

        // ── Clasificación contra el registro ──
        private sealed class FakeTools : IGxToolsWrapper
        {
            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session) => null;
            public IEnumerable<string> GetAvailableToolNames() => new[] { "get_source_part", "add_variable" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new ToolSchema[0];
            public bool IsWriteTool(string toolName) => toolName == "add_variable";
            public IKbTool GetTool(string toolName) => null;
        }

        [Test]
        public void Classify_UsaElRegistro()
        {
            var t = new FakeTools();
            Assert.AreEqual(AgentToolKind.Read, AgentWritePolicy.Classify(t, "get_source_part"));
            Assert.AreEqual(AgentToolKind.Write, AgentWritePolicy.Classify(t, "gxbrain_add_variable"));
            Assert.AreEqual(AgentToolKind.Unknown, AgentWritePolicy.Classify(t, "no_existe"));
        }

        [Test]
        public void ListaUnica_NoIncluyeToolsEstructuralesPeligrosas()
        {
            foreach (var bad in new[] { "create_object", "delete_object", "rename_object", "import_xpz", "restore_object", "empty_recycle_bin" })
                Assert.IsFalse(AgentWritePolicy.IsAllowedWriteTool(bad), bad);
            Assert.IsTrue(AgentWritePolicy.IsAllowedWriteTool("suggest_code_hunks"));
        }
    }
}
