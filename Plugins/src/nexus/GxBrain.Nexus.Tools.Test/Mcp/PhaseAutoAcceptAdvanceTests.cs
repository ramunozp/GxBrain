using System.Collections.Generic;
using System.Reflection;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    // Cobertura nueva (corrida 2026-07-23_222309_autoaccept-validacion-tarjeta-agente, build 1651):
    // Problema 1 (/autoaccept se apagaba antes de tiempo en fase intermedia) y Problema 3 (tarjeta
    // contradictoria del agente). GxBrainCoordinator no puede instanciarse "en vivo" (necesita
    // sesión GeneXus/WebView2 real para arrancar el pipeline completo — ver comentarios en
    // PhaseOrchestratorTests.cs), pero SU CONSTRUCTOR es trivial (solo asigna SessionContext), así
    // que SÍ se puede construir una instancia inerte y invocar por reflexión los métodos privados
    // puros que estos dos fixes tocaron (ActionsMatchCurrentPhase, TryAdvancePhaseAfterApply,
    // BuildNoActionableChangeCard) — ninguno de ellos, en los caminos ejercitados aquí, toca el SDK
    // Artech ni un WebView2 real (Origin="terminal" evita el disparo de ExecuteNextPhase en
    // Task.Run; _toolsWrapper se deja null a propósito, que es justamente lo que
    // CheckObjectsExistInKb/SweepResidualTempObjects ya contemplan como "no hay tools, no hacer
    // nada" en vez de explotar).
    [TestFixture]
    public class PhaseAutoAcceptAdvanceTests
    {
        private static GxBrainCoordinator NewCoordinator()
            => new GxBrainCoordinator(new SessionContext("test", "Data Source=test"));

        private static FieldInfo Field(string name)
            => typeof(GxBrainCoordinator).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);

        private static void SetPhaseOrch(GxBrainCoordinator c, PhaseOrchestrator po)
            => Field("_phaseOrch").SetValue(c, po);

        private static void SetAutoAccept(GxBrainCoordinator c, bool value)
            => Field("_autoAcceptActive").SetValue(c, value);

        private static bool GetAutoAccept(GxBrainCoordinator c)
            => (bool)Field("_autoAcceptActive").GetValue(c);

        private static bool InvokeActionsMatchCurrentPhase(GxBrainCoordinator c, List<ToolCallEntry> actions)
        {
            var m = typeof(GxBrainCoordinator).GetMethod("ActionsMatchCurrentPhase", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(m, "ActionsMatchCurrentPhase no encontrado por reflexión — cambió de firma/nombre.");
            return (bool)m.Invoke(c, new object[] { actions });
        }

        private static void InvokeTryAdvancePhaseAfterApply(GxBrainCoordinator c, List<ToolCallEntry> actions, string appliedMsg)
        {
            var m = typeof(GxBrainCoordinator).GetMethod("TryAdvancePhaseAfterApply", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(m, "TryAdvancePhaseAfterApply no encontrado por reflexión — cambió de firma/nombre.");
            m.Invoke(c, new object[] { actions, appliedMsg });
        }

        private static List<ToolCallEntry> Actions(string tool, string objectName, string objectType = null)
        {
            var p = new Dictionary<string, object> { { "objectName", objectName } };
            if (objectType != null) p["objectType"] = objectType;
            return new List<ToolCallEntry> { new ToolCallEntry { Tool = tool, Parameters = p } };
        }

        private static PhaseOrchestrator TwoPhaseOrchestrator()
        {
            var po = new PhaseOrchestrator(new RollbackManager());
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number = 1, Description = "Crear TarjetaCliente", ObjectNames = new List<string> { "TarjetaCliente" } },
                new PhaseDefinition { Number = 2, Description = "Crear AuditoriaSeguridad", ObjectNames = new List<string> { "AuditoriaSeguridad" } }
            }, origin: "terminal"); // "terminal" evita que TryAdvancePhaseAfterApply dispare Task.Run(ExecuteNextPhase)
            return po;
        }

        // ── (a) Fase intermedia, nombre EXACTO — ActionsMatchCurrentPhase ─────

        [Test]
        public void ActionsMatchCurrentPhase_NombreExactoDeLaFaseActual_DevuelveTrue()
        {
            var c = NewCoordinator();
            SetPhaseOrch(c, TwoPhaseOrchestrator()); // fase actual = 1 (TarjetaCliente)
            var actions = Actions("add_transaction_attribute", "TarjetaCliente");

            var result = InvokeActionsMatchCurrentPhase(c, actions);

            Assert.IsTrue(result, "Un objectName idéntico al declarado por la fase actual debe matchear.");
        }

        // ── (b) Fase intermedia, renombre TOLERADO — ActionsMatchCurrentPhase ─

        [Test]
        public void ActionsMatchCurrentPhase_RenombreToleradoDeObjetoNuevo_DevuelveTrue()
        {
            var c = NewCoordinator();
            var po = new PhaseOrchestrator(new RollbackManager());
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition
                {
                    Number = 1,
                    Description = "Crear ValidarCapacidadCamionYActualizar",
                    ObjectNames = new List<string> { "ValidarCapacidadCamionYActualizar" },
                    ObjectTypes = new Dictionary<string, string> { { "ValidarCapacidadCamionYActualizar", "Procedure" } }
                }
            }, origin: "terminal");
            SetPhaseOrch(c, po);

            // El modelo acorta el nombre por límite de longitud de la KB — mismo bug real 2026-07-19
            // documentado en ComputeToleratedPhaseRename.
            var actions = Actions("create_object", "ValidarCapViaje", "Procedure");

            var result = InvokeActionsMatchCurrentPhase(c, actions);

            Assert.IsTrue(result, "Un create_object con nombre acortado (mismo tipo, único objeto nuevo declarado) debe tolerarse como match.");
        }

        // ── No-match real: no debe confundirse con un renombre tolerado ───────

        [Test]
        public void ActionsMatchCurrentPhase_ObjetoDeOtraFase_DevuelveFalse()
        {
            var c = NewCoordinator();
            SetPhaseOrch(c, TwoPhaseOrchestrator()); // fase actual = 1 (TarjetaCliente)
            var actions = Actions("add_transaction_attribute", "AuditoriaSeguridad"); // objeto de la fase 2

            var result = InvokeActionsMatchCurrentPhase(c, actions);

            Assert.IsFalse(result, "Un objectName que pertenece a otra fase (no la actual) no debe matchear.");
        }

        // ── (a)/(b) vía TryAdvancePhaseAfterApply: /autoaccept sobrevive cuando SÍ matchea ──

        [Test]
        public void TryAdvancePhaseAfterApply_FaseIntermediaConNombreExacto_NoApagaAutoAcceptYAvanza()
        {
            var c = NewCoordinator();
            var po = TwoPhaseOrchestrator();
            SetPhaseOrch(c, po);
            SetAutoAccept(c, true);

            InvokeTryAdvancePhaseAfterApply(c, Actions("add_transaction_attribute", "TarjetaCliente"), "Fase 1 aplicada");

            Assert.IsTrue(GetAutoAccept(c), "/autoaccept no debe apagarse al aplicar la fase intermedia (no es la última).");
            Assert.IsTrue(po.IsActive, "El orquestador debe seguir activo.");
            Assert.AreEqual(2, po.CurrentPhase.Number, "Debe haber avanzado a la fase 2 tras aplicar la fase 1.");
        }

        [Test]
        public void TryAdvancePhaseAfterApply_FaseIntermediaConRenombreTolerado_NoApagaAutoAcceptYAvanza()
        {
            var c = NewCoordinator();
            var po = new PhaseOrchestrator(new RollbackManager());
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition
                {
                    Number = 1, Description = "F1", ObjectNames = new List<string> { "NombreLargoQueSeAcorta" },
                    ObjectTypes = new Dictionary<string, string> { { "NombreLargoQueSeAcorta", "Procedure" } }
                },
                new PhaseDefinition { Number = 2, Description = "F2", ObjectNames = new List<string> { "P_B" } }
            }, origin: "terminal");
            SetPhaseOrch(c, po);
            SetAutoAccept(c, true);

            InvokeTryAdvancePhaseAfterApply(c, Actions("create_object", "NombreCorto", "Procedure"), "Fase 1 aplicada");

            Assert.IsTrue(GetAutoAccept(c), "/autoaccept no debe apagarse cuando el match fue por renombre tolerado.");
            Assert.AreEqual(2, po.CurrentPhase.Number, "Debe haber avanzado a la fase 2.");
        }

        // ── No-match transitorio en fase intermedia: NO debe apagar /autoaccept (fix 1b) ──

        [Test]
        public void TryAdvancePhaseAfterApply_NoMatchEnFaseIntermedia_NoApagaAutoAcceptNiAvanza()
        {
            var c = NewCoordinator();
            var po = TwoPhaseOrchestrator();
            SetPhaseOrch(c, po);
            SetAutoAccept(c, true);

            // Acción de un botón viejo / objeto que no pertenece a la fase actual (1: TarjetaCliente).
            InvokeTryAdvancePhaseAfterApply(c, Actions("set_part_content", "ObjetoQueNoEsDeEstaFase"), "aplicado");

            Assert.IsTrue(GetAutoAccept(c),
                "Causa raíz del Problema 1: un no-match transitorio en fase intermedia NUNCA debe apagar /autoaccept mientras el orquestador siga activo.");
            Assert.IsTrue(po.IsActive, "El orquestador debe seguir activo.");
            Assert.AreEqual(1, po.CurrentPhase.Number, "No debe haber avanzado de fase — el no-match no corresponde a un avance real.");
        }

        // ── (c) Plan sin fases (o última fase completada): SIGUE apagando /autoaccept ─────

        [Test]
        public void TryAdvancePhaseAfterApply_SinOrquestadorDeFases_ApagaAutoAccept()
        {
            var c = NewCoordinator();
            SetPhaseOrch(c, null); // plan sin fases
            SetAutoAccept(c, true);

            InvokeTryAdvancePhaseAfterApply(c, Actions("create_object", "P_Simple"), "aplicado");

            Assert.IsFalse(GetAutoAccept(c), "Un plan SIN fases debe seguir apagando /autoaccept al aplicarse — comportamiento preservado.");
        }

        [Test]
        public void TryAdvancePhaseAfterApply_UltimaFaseCompletada_ApagaAutoAccept()
        {
            var c = NewCoordinator();
            var po = new PhaseOrchestrator(new RollbackManager());
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number = 1, Description = "Única fase", ObjectNames = new List<string> { "P_Unico" } }
            }, origin: "terminal");
            SetPhaseOrch(c, po);
            SetAutoAccept(c, true);

            InvokeTryAdvancePhaseAfterApply(c, Actions("create_object", "P_Unico"), "Fase 1 aplicada");

            Assert.IsFalse(GetAutoAccept(c), "Al completarse la ÚLTIMA fase (no queda ninguna pendiente), /autoaccept debe apagarse — comportamiento preservado (camino correcto, no tocado por el fix).");
            Assert.IsFalse(po.IsActive);
        }

        // ── La fase avanza solo con TODOS sus objetos aplicados ──

        [Test]
        public void TryAdvancePhaseAfterApply_FaseConVariosObjetos_AvanzaSoloAlAplicarlosTodos()
        {
            var c = NewCoordinator();
            var po = new PhaseOrchestrator(new RollbackManager());
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number = 1, Description = "F1", ObjectNames = new List<string> { "Grupo", "TrnA", "TrnB" } },
                new PhaseDefinition { Number = 2, Description = "F2", ObjectNames = new List<string> { "P_B" } }
            }, origin: "terminal");
            SetPhaseOrch(c, po);
            SetAutoAccept(c, true);

            InvokeTryAdvancePhaseAfterApply(c, Actions("create_subtype_group", "Grupo"), "aplicado");
            InvokeTryAdvancePhaseAfterApply(c, Actions("create_object", "TrnA", "Transaction"), "aplicado");

            Assert.AreEqual(1, po.CurrentPhase.Number, "Falta TrnB: la fase no debe avanzar.");
            Assert.IsTrue(GetAutoAccept(c));

            InvokeTryAdvancePhaseAfterApply(c, Actions("create_object", "TrnB", "Transaction"), "aplicado");

            Assert.AreEqual(2, po.CurrentPhase.Number);
        }

        // ── Problema 3: BuildNoActionableChangeCard ───────────────────────────

        private static (string header, string body) InvokeBuildNoActionableChangeCard(
            GxBrainCoordinator c, AgentDefinition agent, string objType, string objName, string explanation)
        {
            var m = typeof(GxBrainCoordinator).GetMethod("BuildNoActionableChangeCard", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(m, "BuildNoActionableChangeCard no encontrado por reflexión — cambió de firma/nombre.");
            var result = m.Invoke(c, new object[] { agent, objType, objName, explanation });
            var header = (string)result.GetType().GetField("Item1").GetValue(result);
            var body = (string)result.GetType().GetField("Item2").GetValue(result);
            return (header, body);
        }

        [Test]
        public void BuildNoActionableChangeCard_SinAccionesConNarrativaSustantiva_EncabezadoDiceCambioAplicable()
        {
            var c = NewCoordinator();
            var agent = new AgentDefinition { Name = "auditor-datos-sensibles" };
            var explanation = "Encontré un campo de contraseña sin encriptar en la Transaction Usuario y propongo agregar una regla de validación.";

            var (header, body) = InvokeBuildNoActionableChangeCard(c, agent, "Transaction", "Usuario", explanation);

            Assert.That(header, Does.Contain("sin un cambio aplicable para proponer"),
                "Con narrativa sustantiva (≥20 caracteres), el encabezado NO debe decir 'sin cambios que proponer' a secas.");
            Assert.That(header, Does.Not.Contain("— sin cambios que proponer"));
            Assert.That(body, Does.Contain(explanation));
        }

        [Test]
        public void BuildNoActionableChangeCard_SinAccionesSinNarrativa_EncabezadoDiceSinCambios()
        {
            var c = NewCoordinator();
            var agent = new AgentDefinition { Name = "auditor-datos-sensibles" };

            var (header, body) = InvokeBuildNoActionableChangeCard(c, agent, "Transaction", "Usuario", explanation: null);

            Assert.That(header, Does.Contain("sin cambios que proponer"),
                "Sin narrativa (explanation vacío/corto), el comportamiento anterior se preserva tal cual.");
            Assert.That(body, Is.EqualTo("Sin detalle adicional."));
        }

        [Test]
        public void BuildNoActionableChangeCard_NarrativaCortaMenorA20Caracteres_SeTrataComoSinNarrativa()
        {
            var c = NewCoordinator();
            var agent = new AgentDefinition { Name = "agente-x" };

            var (header, _) = InvokeBuildNoActionableChangeCard(c, agent, "Transaction", "Usuario", explanation: "todo bien.");

            Assert.That(header, Does.Contain("sin cambios que proponer"),
                "Una explicación de menos de 20 caracteres no cuenta como narrativa sustantiva (mismo umbral que especificó el Architect).");
        }
    }
}
