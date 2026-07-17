using NUnit.Framework;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using System.Collections.Generic;
using System;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    [TestFixture]
    public class PhaseOrchestratorTests
    {
        // ── RollbackManager checkpoint tests ──────────────────────────────────

        [Test]
        public void RollbackManager_SaveCheckpoint_DevuelveCountActual()
        {
            var rm = new RollbackManager();
            rm.Push(new RollbackEntry { Tool = "delete_object", Parameters = new Dictionary<string, object>() });
            rm.Push(new RollbackEntry { Tool = "delete_object", Parameters = new Dictionary<string, object>() });
            var cp = rm.SaveCheckpoint();
            Assert.AreEqual(2, cp);
        }

        [Test]
        public void RollbackManager_RollbackToCheckpoint_DejaStackEnCheckpoint()
        {
            var rm = new RollbackManager();
            rm.Push(new RollbackEntry { Tool = "noop", Parameters = new Dictionary<string, object>() });
            var cp = rm.SaveCheckpoint(); // cp=1
            rm.Push(new RollbackEntry { Tool = "noop", Parameters = new Dictionary<string, object>() });
            rm.Push(new RollbackEntry { Tool = "noop", Parameters = new Dictionary<string, object>() });
            Assert.AreEqual(3, rm.Count);

            var tools = new FakeToolsWrapper();
            var session = new SessionContext("test", "Data Source=test");
            rm.RollbackToCheckpoint(cp, session, tools);
            Assert.AreEqual(cp, rm.Count);
        }

        [Test]
        public void RollbackManager_RollbackToCheckpoint_ConCheckpointCero_LimpiaStack()
        {
            var rm = new RollbackManager();
            rm.Push(new RollbackEntry { Tool = "noop", Parameters = new Dictionary<string, object>() });
            rm.Push(new RollbackEntry { Tool = "noop", Parameters = new Dictionary<string, object>() });
            var tools = new FakeToolsWrapper();
            var session = new SessionContext("test", "Data Source=test");
            rm.RollbackToCheckpoint(0, session, tools);
            Assert.AreEqual(0, rm.Count);
        }

        [Test]
        public void RollbackManager_RollbackToCheckpoint_CheckpointIgualActual_NadaCambia()
        {
            var rm = new RollbackManager();
            rm.Push(new RollbackEntry { Tool = "noop", Parameters = new Dictionary<string, object>() });
            var cp = rm.SaveCheckpoint(); // cp=1
            // No se agrega nada después del checkpoint
            var tools = new FakeToolsWrapper();
            rm.RollbackToCheckpoint(cp, session: new SessionContext("test", "Data Source=test"), tools: tools);
            Assert.AreEqual(1, rm.Count);
        }

        // ── PhaseOrchestrator tests (Task 2) ─────────────────────────────────

        [Test]
        public void PhaseOrchestrator_InicialmenteInactivo()
        {
            var rm = new RollbackManager();
            var po = new PhaseOrchestrator(rm);
            Assert.IsFalse(po.IsActive);
            Assert.IsNull(po.CurrentPhase);
        }

        [Test]
        public void PhaseOrchestrator_StartPhases_ActivaYApuntaAFase1()
        {
            var rm = new RollbackManager();
            var po = new PhaseOrchestrator(rm);
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number=1, Description="Crear P_A", ObjectNames=new List<string>{"P_A"} },
                new PhaseDefinition { Number=2, Description="Crear P_B", ObjectNames=new List<string>{"P_B"} }
            });
            Assert.IsTrue(po.IsActive);
            Assert.AreEqual(1, po.CurrentPhase.Number);
            Assert.AreEqual(2, po.TotalPhases);
        }

        [Test]
        public void PhaseOrchestrator_AdvanceToNextPhase_AvanzaYRetornaTrueHastaElFinal()
        {
            var rm = new RollbackManager();
            var po = new PhaseOrchestrator(rm);
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number=1, Description="F1", ObjectNames=new List<string>{"A"} },
                new PhaseDefinition { Number=2, Description="F2", ObjectNames=new List<string>{"B"} }
            });
            po.MarkPhaseApplied("F1 aplicada: creado P_A con variables X, Y");
            bool hasNext = po.AdvanceToNextPhase();
            Assert.IsTrue(hasNext);
            Assert.AreEqual(2, po.CurrentPhase.Number);

            po.MarkPhaseApplied("F2 aplicada: creado P_B");
            bool done = po.AdvanceToNextPhase();
            Assert.IsFalse(done);
            Assert.IsFalse(po.IsActive);
        }

        [Test]
        public void PhaseOrchestrator_GetPreviousPhasesContext_IncludeResumenes()
        {
            var rm = new RollbackManager();
            var po = new PhaseOrchestrator(rm);
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number=1, Description="F1", ObjectNames=new List<string>{"A"} },
                new PhaseDefinition { Number=2, Description="F2", ObjectNames=new List<string>{"B"} }
            });
            po.MarkPhaseApplied("Fase 1: creado P_A con &pMonto");
            po.AdvanceToNextPhase();
            var ctx = po.GetPreviousPhasesContext();
            Assert.That(ctx, Does.Contain("Fase 1"));
            Assert.That(ctx, Does.Contain("P_A"));
        }

        [Test]
        public void PhaseOrchestrator_RollbackAllPhases_LimpiaPhasesYStack()
        {
            var rm = new RollbackManager();
            var po = new PhaseOrchestrator(rm);
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number=1, Description="F1", ObjectNames=new List<string>{"A"} }
            });
            // Simular que se aplicaron ops
            rm.Push(new RollbackEntry { Tool = "noop", Parameters = new System.Collections.Generic.Dictionary<string,object>() });
            rm.Push(new RollbackEntry { Tool = "noop", Parameters = new System.Collections.Generic.Dictionary<string,object>() });

            var tools = new FakeToolsWrapper();
            po.RollbackAllPhases(new SessionContext("test", "Data Source=test"), tools);

            Assert.IsFalse(po.IsActive);
            // El stack debe haber vuelto al punto antes de StartPhases (checkpoint global = 0 en este test)
            Assert.AreEqual(0, rm.Count);
        }

        // ── PhaseDetector tests ──────────────────────────────────────────────────

        [Test]
        public void PhaseDetector_GetModelTier_FreeModelEsFree()
        {
            Assert.AreEqual(ModelTier.Free, PhaseDetector.GetModelTier("opencode/deepseek-v4-flash-free"));
            Assert.AreEqual(ModelTier.Free, PhaseDetector.GetModelTier("llama-3-trial"));
        }

        [Test]
        public void PhaseDetector_GetModelTier_GptEsPaidStandardOLarge()
        {
            Assert.AreEqual(ModelTier.PaidStandard, PhaseDetector.GetModelTier("openai/gpt-3.5-turbo"));
            Assert.AreEqual(ModelTier.PaidLarge,    PhaseDetector.GetModelTier("openai/gpt-4o"));
            Assert.AreEqual(ModelTier.PaidLarge,    PhaseDetector.GetModelTier("anthropic/claude-opus-4-8"));
        }

        [Test]
        public void PhaseDetector_ShouldUsePhases_DosObjetos_RetornaTrue()
        {
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "P_Ventas", "P_Impuesto", "P_Utilidad" };
            bool result = PhaseDetector.ShouldUsePhases(
                "Crea el procedure P_Ventas y también modifica P_Impuesto para que llame a P_Ventas",
                "openai/gpt-4o",
                known
            );
            Assert.IsTrue(result);
        }

        [Test]
        public void PhaseDetector_ShouldUsePhases_PromptLargoFree_RetornaTrue()
        {
            var longPrompt = new string('x', 700); // > 600 chars (umbral free)
            bool result = PhaseDetector.ShouldUsePhases(longPrompt, "deepseek-free", new HashSet<string>());
            Assert.IsTrue(result);
        }

        [Test]
        public void PhaseDetector_ShouldUsePhases_PromptCortoUnObjeto_NoPaid_RetornaFalse()
        {
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "P_Utilidad" };
            bool result = PhaseDetector.ShouldUsePhases(
                "Agregá una variable numérica a P_Utilidad",
                "openai/gpt-4o",
                known
            );
            Assert.IsFalse(result);
        }

        [Test]
        public void PhaseDetector_GetPhaseLimits_FreeEsMasRestrictivo()
        {
            var (maxObjFree,  maxCharsFree,  _) = PhaseDetector.GetPhaseLimits(ModelTier.Free);
            var (maxObjLarge, maxCharsLarge, _) = PhaseDetector.GetPhaseLimits(ModelTier.PaidLarge);
            Assert.Less(maxObjFree,   maxObjLarge);
            Assert.Less(maxCharsFree, maxCharsLarge);
        }
    }

    // ── Fake helper ─────────────────────────────────────────────────────────
    public class FakeToolsWrapper : IGxToolsWrapper
    {
        public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            => ToolResult.Ok(null);

        public IEnumerable<string> GetAvailableToolNames()
            => new List<string>();

        public IEnumerable<ToolSchema> GetToolSchemas()
            => new List<ToolSchema>();

        public bool IsWriteTool(string toolName)
            => false;

        public IKbTool GetTool(string toolName)
            => null;
    }
}
