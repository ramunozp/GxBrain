using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.ReadOnlyGuide;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.ReadOnlyGuide
{
    // Informe L6: `confirmed` en apply_plan, dos listas en el texto, desactivar sin repetir lo confirmado y clave estable.
    [TestFixture]
    public class GuidedConfirmTests
    {
        private static ToolCallEntry Act(string tool, params (string Key, object Value)[] parameters)
        {
            var d = new Dictionary<string, object>();
            foreach (var p in parameters) d[p.Key] = p.Value;
            return new ToolCallEntry { Tool = tool, Parameters = d };
        }

        // Plan con una acción que se lee de la KB (borrar X) y otra que no se puede leer (menú).
        private static List<ToolCallEntry> PlanMixto() => new List<ToolCallEntry>
        {
            Act("delete_object", ("objectName", "X"), ("objectType", "Procedure")),
            Act("add_menu_option", ("menuName", "Menu"), ("optionName", "Opcion"))
        };

        // Lectura falsa: X existe (exists=true) o no existe (exists=false).
        private static GuidedReadRunner.ReadTool Existe(bool existe) =>
            (tool, args) => ToolResult.Ok(new { exists = existe, objectName = "X" });

        private static GuidedApplyResult Revisar(GuidedReviewFlow flow, string planId, List<ToolCallEntry> plan,
            bool confirmed, GuidedReadRunner.ReadTool read, string lang = "es") =>
            flow.Apply(planId, plan, lang, a => null, read, confirmed);

        [Test]
        public void L6_1_ConfirmedCompletaSoloLoNoLegible()
        {
            var flow = new GuidedReviewFlow();
            var plan = PlanMixto();
            Revisar(flow, "A", plan, false, Existe(false)); // guía

            var sinConfirmar = Revisar(flow, "A", plan, false, Existe(false));
            Assert.That(sinConfirmar.Kind, Is.EqualTo(GuidedApplyKind.Pending));
            Assert.That(sinConfirmar.OnlyUnverifiable, Is.True);

            var confirmado = Revisar(flow, "A", plan, true, Existe(false));
            Assert.That(confirmado.Kind, Is.EqualTo(GuidedApplyKind.Complete));
        }

        [Test]
        public void L6_1_ConfirmedNoCompletaLoLegibleQueFalta()
        {
            var flow = new GuidedReviewFlow();
            var plan = PlanMixto();
            Revisar(flow, "B", plan, false, Existe(true)); // guía

            var confirmadoPeroFalta = Revisar(flow, "B", plan, true, Existe(true));
            Assert.That(confirmadoPeroFalta.Kind, Is.EqualTo(GuidedApplyKind.Pending));
            Assert.That(confirmadoPeroFalta.OnlyUnverifiable, Is.False);

            // Lo confirmado se recuerda: cuando lo legible ya está, el plan queda completo sin volver a preguntar.
            var despues = Revisar(flow, "B", plan, false, Existe(false));
            Assert.That(despues.Kind, Is.EqualTo(GuidedApplyKind.Complete));
        }

        [TestCase("es")]
        [TestCase("en")]
        [TestCase("pt")]
        public void L6_2_TextoSeparaFaltaDeNoComprobable(string lang)
        {
            var flow = new GuidedReviewFlow();
            var plan = PlanMixto();
            var planId = "C-" + lang;
            Revisar(flow, planId, plan, false, Existe(true), lang); // guía

            var r = Revisar(flow, planId, plan, false, Existe(true), lang);
            var falta = r.Text.IndexOf(GuidedReadOnlyTexts.MissingHeader(lang), System.StringComparison.Ordinal);
            var noComprobable = r.Text.IndexOf(GuidedReadOnlyTexts.UnverifiableHeader(lang), System.StringComparison.Ordinal);
            Assert.That(falta, Is.GreaterThanOrEqualTo(0));
            Assert.That(noComprobable, Is.GreaterThan(falta));
        }

        [Test]
        public void L6_2_SoloNoComprobablePreguntaYExplicaConfirmed()
        {
            var flow = new GuidedReviewFlow();
            var plan = PlanMixto();
            Revisar(flow, "D", plan, false, Existe(false)); // guía

            var r = Revisar(flow, "D", plan, false, Existe(false));
            Assert.That(r.Text, Does.Contain(GuidedReadOnlyTexts.ConfirmHint("es")));
            Assert.That(r.Text, Does.Not.Contain(GuidedReadOnlyTexts.MissingHeader("es")));
        }

        [Test]
        public void L6_3_DesactivarNoRepiteLoConfirmado()
        {
            var flow = new GuidedReviewFlow();
            var plan = PlanMixto();
            Revisar(flow, "E", plan, false, Existe(true)); // guía
            Revisar(flow, "E", plan, true, Existe(true));  // el usuario confirma lo no legible

            var kept = flow.DropSatisfied("E", plan, "es", Existe(false), out int dropped);
            Assert.That(dropped, Is.EqualTo(2));
            Assert.That(kept.Count, Is.EqualTo(0));
        }

        [Test]
        public void L6_3_DesactivarSinConfirmarMantieneLoNoComprobable()
        {
            var flow = new GuidedReviewFlow();
            var plan = PlanMixto();
            Revisar(flow, "F", plan, false, Existe(true)); // guía

            var kept = flow.DropSatisfied("F", plan, "es", Existe(false), out int dropped);
            Assert.That(dropped, Is.EqualTo(1));
            Assert.That(kept.Count, Is.EqualTo(1));
            Assert.That(kept[0].Tool, Is.EqualTo("add_menu_option"));
        }

        [Test]
        public void L6_4_ClaveNoDependeDelOrdenDeParametros()
        {
            var a = new List<ToolCallEntry> { Act("add_variable", ("objectName", "P"), ("name", "V"), ("type", "Numeric")) };
            var b = new List<ToolCallEntry> { Act("add_variable", ("type", "Numeric"), ("name", "V"), ("objectName", "P")) };
            Assert.That(GuidedPlanKey.Of(null, b), Is.EqualTo(GuidedPlanKey.Of(null, a)));
        }

        [Test]
        public void L6_4_ClaveConPlanIdEsElPlanId()
        {
            var a = new List<ToolCallEntry> { Act("add_variable", ("objectName", "P")) };
            Assert.That(GuidedPlanKey.Of("plan-1", a), Is.EqualTo("plan-1"));
        }

        [TestCase("es", "Ya lo hice, revisar")]
        [TestCase("en", "Already did it, review")]
        [TestCase("pt", "Já fiz, revisar")]
        public void L6_4_TextoDelBotonEnTresIdiomas(string lang, string esperado)
        {
            Assert.That(GuidedReadOnlyTexts.ReviewButton(lang), Is.EqualTo(esperado));
        }
    }
}
