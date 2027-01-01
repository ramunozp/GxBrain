using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Guided;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Plugin.ReadOnlyGuide;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Solo lectura: guía, revisión contra la KB, desactivar a mitad, aviso una vez por pedido.</summary>
    [TestFixture]
    public class ReadOnlyGuideTests
    {
        private static ToolCallEntry Crear(string tipo, string nombre) => new ToolCallEntry
        {
            Tool = "create_object",
            Parameters = new Dictionary<string, object>
            {
                ["objectType"] = tipo, ["objectName"] = nombre, ["description"] = "Prueba " + nombre
            }
        };

        // Lectura falsa: solo "existe" para los nombres dados; registra cada tool pedida.
        private sealed class KbDoble
        {
            public readonly List<string> Tools = new List<string>();
            private readonly HashSet<string> _existentes;
            public KbDoble(params string[] existentes) { _existentes = new HashSet<string>(existentes); }

            public ToolResult Leer(string tool, Dictionary<string, object> args)
            {
                Tools.Add(tool);
                var nombre = args.TryGetValue("objectName", out var n) ? n?.ToString() : null;
                return ToolResult.Ok(new { exists = nombre != null && _existentes.Contains(nombre) });
            }
        }

        [Test]
        public void Guia_PrimeraLlamada_DevuelveGuiaYNoLeeLaKb()
        {
            var flow = new GuidedReviewFlow();
            var kb = new KbDoble();
            var plan = new List<ToolCallEntry> { Crear("Procedure", "PruebaGuia") };

            var r = flow.Apply("p1", plan, "es", null, kb.Leer);

            Assert.That(r.Kind, Is.EqualTo(GuidedApplyKind.Guide));
            Assert.That(r.Text, Does.Contain("PruebaGuia"));
            Assert.That(r.Text, Does.Contain(Core.Localization.Msg.GuideAskForReview("es")));
            Assert.That(kb.Tools, Is.Empty);
            Assert.That(flow.IsGuided("p1"), Is.True);
        }

        [Test]
        public void Revision_ConFaltantes_ListaLoQueFalta_YNoCierra()
        {
            var flow = new GuidedReviewFlow();
            var plan = new List<ToolCallEntry> { Crear("Procedure", "PruebaFalta") };
            flow.Apply("p2", plan, "es", null, new KbDoble().Leer);

            var r = flow.Apply("p2", plan, "es", null, new KbDoble().Leer);

            Assert.That(r.Kind, Is.EqualTo(GuidedApplyKind.Pending));
            // El encabezado cuenta objetos pendientes (L7), no comprobaciones.
            Assert.That(r.Text, Does.Contain(GxBrain.Nexus.Plugin.ReadOnlyGuide.GuidedReadOnlyTexts.ReviewPendingObjects("es", 1)));
            Assert.That(flow.IsGuided("p2"), Is.True);
        }

        [Test]
        public void Revision_Completa_CierraElPlan()
        {
            var flow = new GuidedReviewFlow();
            var plan = new List<ToolCallEntry> { Crear("Procedure", "PruebaOk") };
            flow.Apply("p3", plan, "es", null, new KbDoble().Leer);

            var r = flow.Apply("p3", plan, "es", null, new KbDoble("PruebaOk").Leer);

            Assert.That(r.Kind, Is.EqualTo(GuidedApplyKind.Complete));
            Assert.That(r.Text, Is.EqualTo(Core.Localization.Msg.ReviewComplete("es")));
            Assert.That(flow.IsGuided("p3"), Is.False);
        }

        [Test]
        public void Revision_SoloLlamaToolsDeLecturaPermitidas()
        {
            var flow = new GuidedReviewFlow();
            var kb = new KbDoble();
            var plan = new List<ToolCallEntry> { Crear("Procedure", "A"), Crear("Transaction", "B") };
            flow.Apply("p4", plan, "es", null, kb.Leer);
            flow.Apply("p4", plan, "es", null, kb.Leer);

            Assert.That(kb.Tools, Is.Not.Empty);
            var fuera = kb.Tools.Where(t => !ReadOnlyToolPolicy.AllowedReadTools.Contains(t)).ToList();
            Assert.That(fuera, Is.Empty, "Tools que no son de lectura: " + string.Join(", ", fuera));
        }

        [Test]
        public void DesactivarAMitad_NoVuelveACrearLoQueYaExiste()
        {
            var flow = new GuidedReviewFlow();
            var plan = new List<ToolCallEntry> { Crear("Procedure", "YaEsta"), Crear("Procedure", "FaltaEsta") };
            flow.Apply("p5", plan, "es", null, new KbDoble().Leer);

            var kept = flow.DropSatisfied("p5", plan, "es", new KbDoble("YaEsta").Leer, out int dropped);

            Assert.That(dropped, Is.EqualTo(1));
            Assert.That(kept.Select(a => a.Parameters["objectName"]).ToList(), Is.EqualTo(new object[] { "FaltaEsta" }));
        }

        [Test]
        public void PlanNoGuiado_DropSatisfied_DevuelveLasMismasAcciones()
        {
            var flow = new GuidedReviewFlow();
            var plan = new List<ToolCallEntry> { Crear("Procedure", "X1") };

            var kept = flow.DropSatisfied("nunca-guiado", plan, "es", new KbDoble("X1").Leer, out int dropped);

            Assert.That(dropped, Is.EqualTo(0));
            Assert.That(kept.Count, Is.EqualTo(1));
        }

        [Test]
        public void AvisoDeSoloLectura_LaInstruccionDejaQueElModeloSepaSiYaPreguntó()
        {
            // Sin compuerta: el aviso sale en cada get_context; la instrucción evita repetir la pregunta.
            Assert.That(GuidedReadOnlyTexts.NoticeInstruction("es"), Does.Contain("no lo repitas"));
            Assert.That(GuidedReadOnlyTexts.NoticeInstruction("es"), Does.Contain("todavía no lo preguntaste"));
        }

        [Test]
        public void Comprobaciones_ObjetoYCodigo_SeEvaluanConLoLeido()
        {
            var existe = new GuidedCheck { Kind = "object_exists", ObjectName = "A", UserText = "Crear A" };
            Assert.That(GuidedReadRules.Missing(existe, JObject.FromObject(new { exists = false })), Is.EqualTo("Crear A"));
            Assert.That(GuidedReadRules.Missing(existe, JObject.FromObject(new { exists = true })), Is.Null);

            var codigo = new GuidedCheck { Kind = "code_in_part", ObjectName = "A", Detail = "Source", Expected = "x = 1;", UserText = "Código" };
            Assert.That(GuidedReadRules.Missing(codigo, JObject.FromObject(new { content = "y = 2;" })), Is.Not.Null);
            Assert.That(GuidedReadRules.Missing(codigo, JObject.FromObject(new { content = "x = 1;" })), Is.Null);
        }
    }
}
