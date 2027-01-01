using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    // Hallazgos 7, 8, 9, 10, 13 y 16 de R2 (solo lectura con algo en marcha). Una prueba por punto de la ficha L5.
    [TestFixture]
    public class ReadOnlyTransitionTests
    {
        // Punto 1: activar solo lectura con una escritura en curso toma efecto al terminar; desactivar es inmediato.
        [Test]
        public void P1_ActivarConOperacionEnCurso_NoRigeHastaQueTermine()
        {
            var sw = new ReadOnlyModeSwitch(false);

            bool now = sw.Request(true, operationInProgress: true);

            Assert.IsFalse(now);
            Assert.IsFalse(sw.Applied, "con la operación en curso no debe regir todavía");
            Assert.IsTrue(sw.Requested);
            Assert.IsTrue(sw.IsPending);

            Assert.IsTrue(sw.OnOperationEnded(operationInProgress: false));
            Assert.IsTrue(sw.Applied, "al terminar la operación debe regir");
            Assert.IsFalse(sw.IsPending);
        }

        [Test]
        public void P1_Desactivar_EsInmediatoAunqueHayOperacion()
        {
            var sw = new ReadOnlyModeSwitch(true);

            sw.Request(false, operationInProgress: true);

            Assert.IsFalse(sw.Applied);
            Assert.IsFalse(sw.Requested);
            Assert.IsFalse(sw.IsPending);
        }

        // Punto 2: abortar fases con solo lectura no deshace nada y conserva el estado; las fases hechas a mano no alarman.
        [Test]
        public void P2_AbortarConSoloLectura_NoDeshaceYConservaEstado()
        {
            var rollback = new RollbackManager();
            var po = new PhaseOrchestrator(rollback);
            po.ReadOnly = () => true;
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number = 1, Description = "F1", ObjectNames = new List<string> { "A" } },
                new PhaseDefinition { Number = 2, Description = "F2", ObjectNames = new List<string> { "B" } }
            });
            po.MarkPhaseApplied("F1 aplicada: creado A");
            rollback.Push(new RollbackEntry { Tool = "delete_object", Parameters = new Dictionary<string, object>() });

            int undone = po.RollbackAllPhases(null, null, out var failed);

            Assert.AreEqual(0, undone, "con solo lectura no se deshace nada");
            Assert.AreEqual(1, failed.Count, "debe decir qué queda aplicado");
            StringAssert.Contains("F1 aplicada", failed[0]);
            Assert.IsTrue(po.IsActive, "el estado para deshacer se conserva");
            Assert.AreEqual(1, rollback.Count, "las operaciones registradas no se tocan");
        }

        [Test]
        public void P2_FasesHechasAMano_NoDisparanAlarma()
        {
            // Sin operaciones registradas no hay nada que deshacer: no es un rollback fallido.
            Assert.IsFalse(ReadOnlyGate.RollbackAlertNeeded(appliedPhases: 1, undoableEntries: 0, undone: 0));
            // Con operaciones registradas y ninguna deshecha, sí es una alarma real.
            Assert.IsTrue(ReadOnlyGate.RollbackAlertNeeded(appliedPhases: 1, undoableEntries: 2, undone: 0));
        }

        // Punto 4: una tool suelta de escritura con solo lectura se rechaza en el momento, con guía a validate_plan.
        [Test]
        public void P4_ToolSueltaConSoloLectura_SeRechazaConGuia()
        {
            var msg = ReadOnlyGate.LooseWriteRejection(readOnly: true, lang: "es", tool: "add_rule");

            Assert.IsNotNull(msg);
            StringAssert.Contains("validate_plan", msg);
            StringAssert.Contains("solo lectura", msg);
            StringAssert.Contains("add_rule", msg);
        }

        [Test]
        public void P4_SinSoloLectura_NoRechaza()
        {
            Assert.IsNull(ReadOnlyGate.LooseWriteRejection(readOnly: false, lang: "es", tool: "add_rule"));
        }

        // Punto 5 (y 16): al activar solo lectura con fases en curso, el aviso sale una sola vez en el siguiente validate/apply.
        [Test]
        public void P5_AvisoUnaVezTrasActivarConFases()
        {
            var sw = new ReadOnlyModeSwitch(false);
            sw.Request(true, operationInProgress: false, phasesActive: true);

            Assert.IsTrue(sw.TakePhaseNotice());
            Assert.IsFalse(sw.TakePhaseNotice(), "el aviso se entrega una sola vez");
        }

        [Test]
        public void P5_AvisoDiferidoSeEntregaAlTerminarLaOperacion()
        {
            var sw = new ReadOnlyModeSwitch(false);
            sw.Request(true, operationInProgress: true, phasesActive: true);
            Assert.IsFalse(sw.TakePhaseNotice(), "todavía no rige");

            sw.OnOperationEnded(operationInProgress: false, phasesActive: true);

            Assert.IsTrue(sw.TakePhaseNotice());
            Assert.IsFalse(sw.TakePhaseNotice());
        }
    }
}
