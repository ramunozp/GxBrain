using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    // L7 punto 1: con solo lectura, cancelar un plan guiado no debe quedar bloqueado si GxBrain no aplicó nada.
    [TestFixture]
    public class ReadOnlyCancelPlanTests
    {
        private static PhaseOrchestrator NewPlan(RollbackManager rollback)
        {
            var po = new PhaseOrchestrator(rollback);
            po.ReadOnly = () => true;
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number = 1, Description = "F1", ObjectNames = new List<string> { "A" } },
                new PhaseDefinition { Number = 2, Description = "F2", ObjectNames = new List<string> { "B" } }
            });
            return po;
        }

        // Plan guiado sin nada aplicado por GxBrain (todo lo hizo el usuario a mano o solo se guió): cancelar cierra el plan.
        [Test]
        public void L7P1_CancelarConSoloLecturaSinNadaAplicado_CierraElPlan()
        {
            var rollback = new RollbackManager();
            var po = NewPlan(rollback);

            int undone = po.RollbackAllPhases(null, null, out var failed);

            Assert.AreEqual(0, undone);
            Assert.IsEmpty(failed, "no queda nada aplicado por GxBrain que deshacer");
            Assert.IsFalse(po.IsActive, "el plan guiado debe poder cancelarse con solo lectura");
            Assert.IsNull(po.RunId, "se limpia el estado de la corrida");
        }

        // Con una operación de GxBrain registrada en esta corrida, el estado sigue conservado (no se cierra).
        [Test]
        public void L7P1_CancelarConSoloLecturaConOperacionPropia_ConservaElPlan()
        {
            var rollback = new RollbackManager();
            var po = NewPlan(rollback);
            po.MarkPhaseApplied("F1 aplicada: creado A");
            rollback.Push(new RollbackEntry { Tool = "delete_object", Parameters = new Dictionary<string, object>() });

            po.RollbackAllPhases(null, null, out var failed);

            Assert.IsTrue(po.IsActive, "hay algo que deshacer: el estado se conserva");
            Assert.AreEqual(1, failed.Count);
            Assert.AreEqual(1, po.UndoableOperations);
        }

        // Las operaciones que existían antes de StartPhases no cuentan como de esta corrida.
        [Test]
        public void L7P1_OperacionesAnterioresAlPlan_NoImpidenCancelar()
        {
            var rollback = new RollbackManager();
            rollback.Push(new RollbackEntry { Tool = "delete_object", Parameters = new Dictionary<string, object>() });
            var po = NewPlan(rollback);

            Assert.AreEqual(0, po.UndoableOperations);
            po.RollbackAllPhases(null, null, out _);

            Assert.IsFalse(po.IsActive);
        }

        [Test]
        public void L7P1_TextoDeCancelacionSinNada_EnTresIdiomas()
        {
            StringAssert.Contains("KB", ReadOnlyTexts.PhasesCancelledByHand("es"));
            StringAssert.Contains("KB", ReadOnlyTexts.PhasesCancelledByHand("en"));
            StringAssert.Contains("KB", ReadOnlyTexts.PhasesCancelledByHand("pt"));
            StringAssert.Contains("cancelado", ReadOnlyTexts.PhasesCancelledByHand("es"));
        }
    }
}
