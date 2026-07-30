using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using Newtonsoft.Json;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Sentinel;
using GxBrain.Sentinel.Execution;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Corrida "2026-07-23_125326_choque-agentes-chat" — cubre C6/D4: el watchdog de tiempo total
    /// de SentinelSvc.Refine() debe distinguirse SIEMPRE de la cancelación manual del usuario.
    /// Un corte por watchdog devuelve RefinerResult{IsValid=false, motivo="watchdog: ..."} SIN
    /// lanzar OperationCanceledException; una cancelación real del usuario sigue lanzando esa
    /// excepción exactamente como antes de este cambio (regla: no romper lo que funciona).
    /// </summary>
    [TestFixture]
    public class SentinelSvcWatchdogTests
    {
        // ── Fakes (mismo patrón que WritePipelineTests.cs) ────────────────────

        // DryRun que SIEMPRE falla (fuerza a Sentinel a entrar en modo de corrección en cada ciclo).
        private sealed class AlwaysFailingTools : IGxToolsWrapper
        {
            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            {
                if (string.Equals(toolName, "add_event", StringComparison.OrdinalIgnoreCase))
                    return ToolResult.Fail("ERROR_GX_SIMULADO: código nunca válido en este test");
                return ToolResult.Ok(new { });
            }
            public IEnumerable<string> GetAvailableToolNames() => new List<string> { "add_event" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;
        }

        // Devuelve SIEMPRE la misma corrección (provoca 'stagnant' y agota rápido cada ciclo del loop).
        private sealed class FixedLlm : ILlmRunner
        {
            public int CallCount;
            public int SleepMsPerCall;
            public LlmResponse Run(LlmRunOptions options, string promptText)
            {
                Interlocked.Increment(ref CallCount);
                if (SleepMsPerCall > 0) Thread.Sleep(SleepMsPerCall);
                return new LlmResponse
                {
                    Explanation = "corregido (siempre igual)",
                    Actions = new List<ToolCallEntry>
                    {
                        new ToolCallEntry
                        {
                            Tool = "add_event",
                            Parameters = new Dictionary<string, object>
                            {
                                { "objectName", "Home" }, { "objectType", "WebPanel" }, { "eventCode", "codigo malo" }
                            }
                        }
                    }
                };
            }
        }

        // Lanza OperationCanceledException en cada llamada — usado para ejercitar la clasificación
        // watchdog-vs-usuario en los catch de Refine() de forma determinística. Nota (ver
        // 06_qa_test_results.log): en la implementación real, ILlmRunner.Run no acepta
        // CancellationToken (documentado por Backend), así que esta excepción hoy solo puede
        // originarse en una cancelación real de sesión — este fake la simula directamente para
        // probar la lógica de clasificación en el catch, no la vía real de disparo.
        private sealed class ThrowingLlm : ILlmRunner
        {
            public int SleepMsBeforeThrow;
            public LlmResponse Run(LlmRunOptions options, string promptText)
            {
                if (SleepMsBeforeThrow > 0) Thread.Sleep(SleepMsBeforeThrow);
                throw new OperationCanceledException("cancelado (simulado por el fake)");
            }
        }

        private static string BuildFailingLlmResponseJson()
        {
            return JsonConvert.SerializeObject(new
            {
                explanation = "x",
                actions = new[]
                {
                    new { tool = "add_event", parameters = new Dictionary<string, object>
                        { { "objectName", "Home" }, { "objectType", "WebPanel" }, { "eventCode", "codigo malo" } } }
                }
            });
        }

        // ── Punto 1 (inicio de ciclo) vs. gap pre-existente en el ValidateStrong del loop ──────────
        //
        // Hallazgo REAL de esta suite (reproducido, no hipótesis): con MaxTotalDuration=0, el
        // watchdogCts se arma con un Timer de .NET (CancellationTokenSource(TimeSpan), net48) que
        // dispara de forma ASÍNCRONA vía ThreadPool — no hay atajo síncrono para due-time=0 en
        // net48. Esto abre una carrera real: el chequeo "if (IsWatchdogCut())" al INICIO del ciclo
        // (Punto 1, SentinelSvc.cs línea ~127) puede evaluar `false` (el timer todavía no disparó) y
        // dejar pasar la ejecución hasta `_dryRun.ValidateStrong(..., linkedCts.Token)` (línea ~152,
        // TODAVÍA DENTRO del ciclo, pero fuera de cualquier try/catch). Si el timer dispara en el
        // instante entre esos dos puntos, `ValidateStrong` lanza `OperationCanceledException` sin
        // que Refine() la clasifique — se propaga TAL CUAL, indistinguible de una cancelación real
        // del usuario para el llamador.
        //
        // Esto es EXACTAMENTE el "gap pre-existente, no tocado" que el propio Backend documentó en
        // 04_backend_report_implementacion.md (sección C6): "el ValidateStrong DENTRO del loop
        // principal (no el de 'última chance') no está envuelto en ningún try/catch — si linkedCts.
        // Token cancela por watchdog exactamente durante esa llamada, la OperationCanceledException
        // se propaga sin clasificar fuera de Refine()".
        //
        // IMPORTANTE — este test es [Explicit] (no corre en la suite normal): al repetir la corrida
        // 5 veces se observaron AMBOS resultados (a veces "Punto 1" gana la carrera y corta limpio
        // SIN excepción; a veces el timer dispara durante el ValidateStrong y la excepción se propaga
        // SIN clasificar). Esa no-determinismo es en sí mismo el hallazgo real — no hay forma de
        // fijar un Assert estable para ambos desenlaces. Se deja como test manual/exploratorio
        // (correr con --TestCaseFilter apuntándolo explícitamente) y el resultado real de ambas
        // corridas queda documentado en 06_qa_test_results.log, no aquí como aserción fija.
        [Test]
        [Explicit("No determinístico: ver 06_qa_test_results.log — documenta un gap real, no una regresión estable.")]
        public void Watchdog_VenceJustoAntesDelValidateStrongDelLoop_ExploratorioNoDeterministico()
        {
            var tools = new AlwaysFailingTools();
            var dry = new DryRunEngine(tools);
            var llm = new FixedLlm();
            var sentinel = new SentinelSvc(llm, dry, maxTotalDuration: TimeSpan.Zero);

            // Sin aserción de excepción fija a propósito — este test es exploratorio (ver comentario
            // arriba). Solo confirma que, en cualquiera de los dos desenlaces, el resultado (si lo
            // hay) nunca queda "a medias" (ni excepción no-OperationCanceledException, ni resultado
            // nulo con IsValid=true espurio).
            RefinerResult result = null;
            try
            {
                result = sentinel.Refine(null, BuildFailingLlmResponseJson(), "WebPanel");
                Assert.That(result.IsValid, Is.False);
            }
            catch (OperationCanceledException)
            {
                // Desenlace observado en algunas corridas — ver hallazgo documentado arriba.
            }
        }

        // ── Cancelación manual del usuario: comportamiento intacto (no regresión) ─────────────────

        [Test]
        public void CancelacionUsuario_TokenYaCancelado_SigueLanzandoOperationCanceledException()
        {
            var tools = new AlwaysFailingTools();
            var dry = new DryRunEngine(tools);
            var llm = new FixedLlm();
            // MaxTotalDuration generoso (default 6 min) — el corte debe venir SOLO del botón "Detener".
            var sentinel = new SentinelSvc(llm, dry);
            var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.Throws<OperationCanceledException>(() =>
            {
                sentinel.Refine(null, BuildFailingLlmResponseJson(), "WebPanel", cancellationToken: cts.Token);
            }, "la cancelación manual del usuario debe seguir relanzando OperationCanceledException, tal como antes de este cambio");
        }

        // ── Punto 2 (catch alrededor de AskLlmToCorrect): clasificación watchdog vs. usuario ───────

        [Test]
        public void Watchdog_ExpiraDuranteLaCorreccion_ElCatchLoClasificaComoWatchdog_SinExcepcion()
        {
            // El LLM (fake) lanza OperationCanceledException tras dormir más que MaxTotalDuration —
            // al momento de la excepción, el watchdog YA venció y el token de usuario NO fue
            // cancelado: el catch debe clasificar esto como "watchdog", no como cancelación de
            // usuario (punto 2, D4/C6). Ver nota en ThrowingLlm sobre el alcance real de esta vía.
            var tools = new AlwaysFailingTools();
            var dry = new DryRunEngine(tools);
            var llm = new ThrowingLlm { SleepMsBeforeThrow = 60 };
            var sentinel = new SentinelSvc(llm, dry, maxTotalDuration: TimeSpan.FromMilliseconds(20));

            RefinerResult result = null;
            Assert.DoesNotThrow(() =>
            {
                result = sentinel.Refine(null, BuildFailingLlmResponseJson(), "WebPanel");
            }, "un corte por watchdog detectado en el catch de AskLlmToCorrect no debe propagar la excepción");

            Assert.That(result, Is.Not.Null);
            Assert.That(result.IsValid, Is.False);
            Assert.That(string.Join(" | ", result.Errors), Does.Contain("watchdog"));
        }

        [Test]
        public void SinWatchdogVencido_ExcepcionDelLlm_SeRelanzaComoAntes()
        {
            // Ninguno de los dos CTS está cancelado en un sentido "watchdog": el watchdog no venció
            // (MaxTotalDuration por defecto, 6 min) y el token de usuario tampoco. Este es el caso
            // "teórico" que el spec pide preservar: seguir relanzando tal como el comportamiento
            // actual (no ocultar un cancel externo/inesperado).
            var tools = new AlwaysFailingTools();
            var dry = new DryRunEngine(tools);
            var llm = new ThrowingLlm(); // lanza inmediatamente, sin dormir

            var sentinel = new SentinelSvc(llm, dry); // MaxTotalDuration default, generoso

            Assert.Throws<OperationCanceledException>(() =>
            {
                sentinel.Refine(null, BuildFailingLlmResponseJson(), "WebPanel");
            });
        }

        // ── Regresión: sin cancelación ni watchdog, la corrección normal sigue funcionando ─────────

        [Test]
        public void SinCancelacionNiWatchdog_FlujoNormalDeCorreccion_NoSeRompe()
        {
            // DryRun pasa a la primera (código válido) — Sentinel no debería ni pedir corrección.
            var tools = new AlwaysPassingTools();
            var dry = new DryRunEngine(tools);
            var llm = new FixedLlm();
            var sentinel = new SentinelSvc(llm, dry);

            var validJson = JsonConvert.SerializeObject(new
            {
                explanation = "x",
                actions = new[]
                {
                    new { tool = "add_event", parameters = new Dictionary<string, object>
                        { { "objectName", "Home" }, { "objectType", "WebPanel" }, { "eventCode", "&x = 1" } } }
                }
            });

            var result = sentinel.Refine(null, validJson, "WebPanel");

            Assert.That(result.IsValid, Is.True);
            Assert.That(llm.CallCount, Is.EqualTo(0), "código válido no debería disparar ninguna corrección");
        }

        private sealed class AlwaysPassingTools : IGxToolsWrapper
        {
            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
                => ToolResult.Ok(new { });
            public IEnumerable<string> GetAvailableToolNames() => new List<string> { "add_event" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;
        }
    }
}
