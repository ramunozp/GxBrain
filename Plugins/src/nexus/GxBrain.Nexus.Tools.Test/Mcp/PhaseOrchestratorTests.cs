using NUnit.Framework;
using GxBrain.Nexus.Plugin;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using System.Collections.Generic;
using System;
using System.Reflection;
using Newtonsoft.Json;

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

        // ── PhaseOrchestrator.Abort() (fix cancelar tarjeta de acciones de fase, 2026-07-23) ──
        //
        // GxBrainCoordinator.PanelWiring.cs (caso "cancelPlan") ahora llama _phaseOrch.Abort()
        // cuando _phaseOrch.IsActive es true (tarjeta de "acciones" de una fase en curso). El
        // guard que antes quedaba roto es exactamente IsActive: FilterActionsToCurrentPhase
        // (GxBrainCoordinator.Phases.cs) descarta acciones fuera de alcance solo cuando
        // "_phaseOrch != null && _phaseOrch.IsActive" es true. Estos tests verifican que Abort()
        // deja ese guard en el estado correcto (IsActive == false) sin depender de instanciar
        // todo GxBrainCoordinator (requiere sesión GeneXus/WebView2 real, no viable en este
        // proyecto de test — ver notas en 06_qa_test_results.log).

        [Test]
        public void PhaseOrchestrator_Abort_ConFaseActiva_DejaInactivoYSinFaseActual()
        {
            var rm = new RollbackManager();
            var po = new PhaseOrchestrator(rm);
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number=1, Description="F1", ObjectNames=new List<string>{"A"} },
                new PhaseDefinition { Number=2, Description="F2", ObjectNames=new List<string>{"B"} }
            });
            Assert.IsTrue(po.IsActive); // precondición: tarjeta de acciones de la fase 1 en curso

            po.Abort();

            Assert.IsFalse(po.IsActive, "IsActive debe quedar en false tras Abort() — es el guard exacto que usa FilterActionsToCurrentPhase para no descartar acciones de turnos siguientes.");
            Assert.IsNull(po.CurrentPhase);
        }

        [Test]
        public void PhaseOrchestrator_Abort_CapturaNumeroDeFaseAntesDeLimpiar()
        {
            // Reproduce el orden exacto de GxBrainCoordinator.PanelWiring.cs (caso cancelPlan):
            // primero se lee CurrentPhase.Number, recién después se llama Abort().
            var rm = new RollbackManager();
            var po = new PhaseOrchestrator(rm);
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number=1, Description="F1", ObjectNames=new List<string>{"A"} },
                new PhaseDefinition { Number=2, Description="F2", ObjectNames=new List<string>{"B"} }
            });
            po.MarkPhaseApplied("F1 aplicada");
            po.AdvanceToNextPhase(); // ahora la fase activa es la 2

            var phNum = po.CurrentPhase?.Number ?? 0;
            po.Abort();

            Assert.AreEqual(2, phNum);
            Assert.IsFalse(po.IsActive);
        }

        [Test]
        public void PhaseOrchestrator_Abort_SinFaseActiva_EsNoOpYSigueInactivo()
        {
            // Cubre el caso de la tarjeta INICIAL de "plan de fases" (antes de confirmarla) y el
            // caso de un plan normal sin fases: _phaseOrch.IsActive ya es false, PanelWiring no
            // entra al bloque "if (_phaseOrch.IsActive)" y Abort() ni se llama. Este test confirma
            // que, aun si se llamara, Abort() sobre un orquestador inactivo no lo deja en un
            // estado distinto (no hay regresión posible aunque cambiara el guard en el futuro).
            var rm = new RollbackManager();
            var po = new PhaseOrchestrator(rm);
            Assert.IsFalse(po.IsActive);

            po.Abort();

            Assert.IsFalse(po.IsActive);
            Assert.IsNull(po.CurrentPhase);
        }

        [Test]
        public void PhaseOrchestrator_Abort_NoRevierteElStackDeRollback()
        {
            // Abort() es "sin reversión automática" (a diferencia de RollbackAllPhases): el
            // mensaje que postea PanelWiring dice explícitamente que las fases ya aplicadas
            // permanecen. Confirma que Abort() no toca el RollbackManager compartido.
            var rm = new RollbackManager();
            rm.Push(new RollbackEntry { Tool = "noop", Parameters = new Dictionary<string, object>() });
            rm.Push(new RollbackEntry { Tool = "noop", Parameters = new Dictionary<string, object>() });
            var po = new PhaseOrchestrator(rm);
            po.StartPhases(new List<PhaseDefinition>
            {
                new PhaseDefinition { Number=1, Description="F1", ObjectNames=new List<string>{"A"} }
            });
            var countBefore = rm.Count;

            po.Abort();

            Assert.AreEqual(countBefore, rm.Count);
            Assert.IsFalse(po.IsActive);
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
                "Agrega una variable numérica a P_Utilidad",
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

        // ── PhaseDefinition.RequestedDetails (fix build 1642, contexto de fase perdido) ────────
        //
        // GxBrainCoordinator no es testeable por unidad fuera de genexus.exe (SessionContext real,
        // KB/model del SDK Artech) — confirmado en corridas de QA anteriores (ver comentario arriba,
        // Abort() tests). Por eso NO se instancia GxBrainCoordinator aquí. Lo que SÍ es aislable:
        // 1) PhaseDefinition (POCO, serialización JSON) — cubierto abajo.
        // 2) SplitOversizedPhases (GxBrainCoordinator.Plan.cs) es 'private static' y no depende de
        //    ningún estado de instancia (no toca SessionContext/KB) — se invoca por reflexión, sin
        //    necesidad de un GxBrainCoordinator vivo.
        // DecomposeIntoPhases y ExecuteNextPhase (donde RequestedDetails realmente viaja end-to-end)
        // SÍ son de instancia y dependen de _llmClient/_phaseOrch/_ctxSvc reales — no aislables aquí;
        // la verificación de ese tramo se hizo por revisión de código (ver 06_qa_test_results.log).

        [Test]
        public void PhaseDefinition_RequestedDetails_SerializaComoRequestedDetailsMinuscula()
        {
            var p = new PhaseDefinition
            {
                Number = 2,
                Description = "Crear transaccion AuditoriaSeguridad con los campos solicitados",
                ObjectNames = new List<string> { "AuditoriaSeguridad" },
                RequestedDetails = "identificador de auditoría, fecha y hora del evento, usuario que " +
                    "realizó la consulta, objeto desde donde se accedió, descripción del motivo"
            };
            var json = JsonConvert.SerializeObject(p);
            Assert.That(json, Does.Contain("\"requestedDetails\":"));
            Assert.That(json, Does.Contain("identificador de auditoría"));
            // Nunca en PascalCase — el panel/otros consumidores esperan camelCase (mismo criterio que
            // number/description/scope, ver comentario en PhaseDefinition.cs).
            Assert.That(json, Does.Not.Contain("\"RequestedDetails\":"));
        }

        [Test]
        public void PhaseDefinition_RequestedDetails_RoundTrip_PreservaTextoVerbatim()
        {
            var original = "Campos: Id, FechaHora, UsuarioConsulta, ObjetoAccedido, Motivo (multilinea\ncon salto de línea)";
            var json = JsonConvert.SerializeObject(new PhaseDefinition { Number = 1, RequestedDetails = original });
            var back = JsonConvert.DeserializeObject<PhaseDefinition>(json);
            Assert.AreEqual(original, back.RequestedDetails, "El texto debe viajar TAL CUAL, sin resumir ni alterar saltos de línea.");
        }

        [Test]
        public void PhaseDefinition_RequestedDetails_Null_NoSeSerializa_NullValueHandlingIgnore()
        {
            // Backward-compat: un productor viejo (o un camino que no llena el campo, ej.
            // BuildPhasesFromActions) no debe emitir 'requestedDetails' — evita romper cualquier
            // consumidor que no conozca el campo.
            var p = new PhaseDefinition { Number = 1, Description = "F1", ObjectNames = new List<string> { "A" } };
            var json = JsonConvert.SerializeObject(p);
            Assert.That(json, Does.Not.Contain("requestedDetails"));
        }

        [Test]
        public void PhaseDefinition_Deserialize_PayloadViejoSinRequestedDetails_NoRompeYQuedaNull()
        {
            // Simula un payload generado ANTES del fix (sin el campo nuevo) — DecomposeIntoPhases
            // guarda el array crudo del LLM; un reintento/caché viejo podría no traer el campo.
            var payloadViejo = "[{\"number\":1,\"description\":\"Crear P_A\",\"objectNames\":[\"P_A\"]," +
                                "\"objectTypes\":{\"P_A\":\"Transaction\"},\"scope\":\"crea P_A\"}]";
            var phases = JsonConvert.DeserializeObject<List<PhaseDefinition>>(payloadViejo);
            Assert.AreEqual(1, phases.Count);
            Assert.IsNull(phases[0].RequestedDetails);
            Assert.AreEqual("Crear P_A", phases[0].Description);
        }

        [Test]
        public void PhaseDefinition_Deserialize_PayloadNuevoConRequestedDetails_LoAsigna()
        {
            var payload = "[{\"number\":2,\"description\":\"Crear AuditoriaSeguridad\",\"objectNames\":[\"AuditoriaSeguridad\"]," +
                          "\"objectTypes\":{\"AuditoriaSeguridad\":\"Transaction\"},\"scope\":\"crea la transaccion\"," +
                          "\"requestedDetails\":\"identificador de auditoría, fecha y hora del evento, usuario que realizó la consulta, objeto desde donde se accedió, descripción del motivo\"}]";
            var phases = JsonConvert.DeserializeObject<List<PhaseDefinition>>(payload);
            Assert.AreEqual(1, phases.Count);
            Assert.That(phases[0].RequestedDetails, Does.Contain("usuario que realizó la consulta"));
        }

        // ── SplitOversizedPhases (GxBrainCoordinator.Plan.cs, private static) — vía reflexión ──

        private static List<PhaseDefinition> InvokeSplitOversizedPhases(List<PhaseDefinition> phases, int maxObjPerPhase)
        {
            var method = typeof(GxBrainCoordinator).GetMethod("SplitOversizedPhases",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method, "SplitOversizedPhases no encontrado por reflexión — cambió de firma/nombre.");
            return (List<PhaseDefinition>)method.Invoke(null, new object[] { phases, maxObjPerPhase });
        }

        [Test]
        public void SplitOversizedPhases_FaseQueExcedeLimite_CopiaRequestedDetailsATodosLosSubChunks()
        {
            var detalle = "campo1, campo2, campo3, campo4 (detalle verbatim del pedido original)";
            var phases = new List<PhaseDefinition>
            {
                new PhaseDefinition
                {
                    Number = 1,
                    Description = "Crear 4 objetos relacionados",
                    ObjectNames = new List<string> { "A", "B", "C", "D" },
                    ObjectTypes = new Dictionary<string, string> { { "A", "Transaction" }, { "B", "Transaction" }, { "C", "Transaction" }, { "D", "Transaction" } },
                    Scope = "alcance original",
                    RequestedDetails = detalle
                }
            };

            var result = InvokeSplitOversizedPhases(phases, 2);

            Assert.AreEqual(2, result.Count, "4 objetos con máximo 2 por fase deben partirse en 2 sub-fases.");
            foreach (var sub in result)
            {
                Assert.AreEqual(detalle, sub.RequestedDetails,
                    "Cada sub-chunk debe conservar el detalle verbatim original — antes del fix se perdía en todos los sub-chunks salvo, potencialmente, el primero.");
                Assert.AreEqual("alcance original", sub.Scope);
            }
        }

        [Test]
        public void SplitOversizedPhases_FaseDentroDelLimite_NoSePartitYConservaRequestedDetails()
        {
            var detalle = "detalle verbatim";
            var phases = new List<PhaseDefinition>
            {
                new PhaseDefinition { Number = 1, Description = "F1", ObjectNames = new List<string> { "A" }, RequestedDetails = detalle }
            };
            var result = InvokeSplitOversizedPhases(phases, 5);
            Assert.AreEqual(1, result.Count);
            Assert.AreEqual(detalle, result[0].RequestedDetails);
            Assert.AreSame(phases[0], result[0], "Una fase que no excede el límite se conserva tal cual (misma referencia), sin reconstruirse.");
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
