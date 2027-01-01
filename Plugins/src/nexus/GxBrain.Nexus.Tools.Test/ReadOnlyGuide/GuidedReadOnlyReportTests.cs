using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Guided;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.ReadOnlyGuide;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.ReadOnlyGuide
{
    // L7 puntos 2, 3 y 4: revisión agrupada por objeto, controles de formulario en la guía y encabezado de fase.
    [TestFixture]
    public class GuidedReadOnlyReportTests
    {
        private static ToolCallEntry Act(string tool, params (string Key, object Value)[] parameters)
        {
            var d = new Dictionary<string, object>();
            foreach (var p in parameters) d[p.Key] = p.Value;
            return new ToolCallEntry { Tool = tool, Parameters = d };
        }

        // Transacción nueva con 8 atributos y una regla.
        private static List<ToolCallEntry> TransactionPlan(string name)
        {
            var plan = new List<ToolCallEntry>
            {
                Act("create_object", ("objectName", name), ("objectType", "Transaction"))
            };
            for (int i = 1; i <= 8; i++)
                plan.Add(Act("add_transaction_attribute", ("objectName", name), ("attributeName", "A" + i),
                    ("dataType", "Character"), ("length", 10), ("levelIndex", 1)));
            plan.Add(Act("add_rule", ("objectName", name), ("objectType", "Transaction"), ("rule", "Rule 'x';")));
            return plan;
        }

        // Lectura falsa: el objeto no existe (ni sus atributos).
        private static readonly GuidedReadRunner.ReadTool Absent =
            (tool, args) => ToolResult.Ok(new { exists = false });

        // Primera llamada da la guía; la segunda, la revisión con la lectura dada.
        private static GuidedApplyResult ReviewOf(List<ToolCallEntry> plan, GuidedReadRunner.ReadTool read, string lang = "es")
        {
            var flow = new GuidedReviewFlow();
            flow.Apply("plan-1", plan, lang, _ => null, read);
            return flow.Apply("plan-1", plan, lang, _ => null, read);
        }

        private static List<string> BulletsOf(string text)
            => text.Split('\n').Where(l => l.StartsWith("- ")).ToList();

        // ── Punto 2: revisión por objeto ──────────────────────────────────────

        [Test]
        public void Punto2_ObjetoQueNoExiste_OcupaUnaSolaLinea()
        {
            var result = ReviewOf(TransactionPlan("X"), Absent);

            Assert.AreEqual(GuidedApplyKind.Pending, result.Kind);
            var bullets = BulletsOf(result.Text);
            Assert.AreEqual(1, bullets.Count, "un objeto que no existe es una sola línea, no una por atributo");
            StringAssert.Contains("Falta crear Transaction `X`", bullets[0]);
            StringAssert.Contains("8 atributos", bullets[0]);
            StringAssert.Contains("sus reglas", bullets[0]);
            StringAssert.DoesNotContain("A1", result.Text, "los atributos que lleva no se listan aparte");
        }

        [Test]
        public void Punto2_EncabezadoCuentaObjetosNoComprobaciones()
        {
            var plan = TransactionPlan("X").Concat(TransactionPlan("Y")).ToList();

            var result = ReviewOf(plan, Absent);

            StringAssert.Contains("faltan 2 objeto(s)", result.Text);
            Assert.AreEqual(2, BulletsOf(result.Text).Count);
        }

        [Test]
        public void Punto2_ObjetoQueExiste_ListaSoloLoQueFalta()
        {
            // Existe X; faltan solo el atributo A8 (los demás están con el mismo tipo y largo).
            GuidedReadRunner.ReadTool read = (tool, args) =>
            {
                if (tool == "check_object_exists") return ToolResult.Ok(new { exists = true });
                if (tool == "get_transaction_attributes")
                    return ToolResult.Ok(new
                    {
                        attributes = Enumerable.Range(1, 7)
                            .Select(i => new { name = "A" + i, type = "Character", length = 10 }).ToArray()
                    });
                return ToolResult.Ok(new { exists = false });
            };
            var plan = new List<ToolCallEntry> { Act("create_object", ("objectName", "X"), ("objectType", "Transaction")) };
            for (int i = 1; i <= 8; i++)
                plan.Add(Act("add_transaction_attribute", ("objectName", "X"), ("attributeName", "A" + i),
                    ("dataType", "Character"), ("length", 10), ("levelIndex", 1)));

            var result = ReviewOf(plan, read);

            var bullets = BulletsOf(result.Text);
            Assert.AreEqual(1, bullets.Count, "solo el atributo que falta");
            StringAssert.Contains("A8", bullets[0]);
            StringAssert.Contains("faltan 1 objeto(s)", result.Text);
        }

        // ── Punto 3: guía de formularios ──────────────────────────────────────

        private const string FormXml =
            "<GxMultiForm>" +
            "<Group controlName=\"Group\" caption=\"\"/>" +
            "<ErrorViewer controlName=\"ErrorViewer\" attribute=\"&amp;Err\"/>" +
            "<data controlName=\"data\" attribute=\"&amp;Nombre\" labelCaption=\"Nombre\"/>" +
            "<Button controlName=\"Button\" labelCaption=\"Aceptar\"/>" +
            "<Label controlName=\"Label\" labelCaption=\"Repetida\"/>" +
            "<Label controlName=\"Label\" labelCaption=\"Repetida\"/>" +
            "</GxMultiForm>";

        [Test]
        public void Punto3_Parse_NoListaErrorViewerNiContenedoresNiRepetidasSinVariable()
        {
            var controls = GuidedFormControls.Parse(FormXml);

            Assert.AreEqual(3, controls.Count);
            CollectionAssert.AreEqual(new[] { "data", "Button", "Label" }, controls.Select(c => c.Control).ToArray());
        }

        [Test]
        public void Punto3_Guia_MuestraCampoParaControlData_ySinErrorViewer()
        {
            var form = Act("set_webform_content", ("objectName", "F"), ("objectType", "WebPanel"), ("content", FormXml));

            var guide = GuidedStepsBuilder.Build(new List<ToolCallEntry> { form }, "es");

            StringAssert.Contains("Campo", guide);
            StringAssert.DoesNotContain("data", guide);
            StringAssert.DoesNotContain("ErrorViewer", guide);
            StringAssert.Contains("Field", GuidedStepsBuilder.Build(new List<ToolCallEntry> { form }, "en"));
        }

        // ── Punto 4: encabezado de fase ───────────────────────────────────────

        [Test]
        public void Punto4_GuiaConFase_LlevaFaseYObjetosDeLaFase()
        {
            var plan = TransactionPlan("X");
            var line = GuidedReadOnlyTexts.PhaseLine("es", 2, 3, 1);

            var guide = GuidedStepsBuilder.Build(plan, "es", null, line);

            StringAssert.Contains("Fase 2 de 3 · 1 objeto(s) para hacer en esta fase", guide);
        }

        [Test]
        public void Punto4_SinFases_NoHayLineaDeFase()
        {
            var guide = GuidedStepsBuilder.Build(TransactionPlan("X"), "es");

            StringAssert.DoesNotContain("para hacer en esta fase", guide);
        }
    }
}
