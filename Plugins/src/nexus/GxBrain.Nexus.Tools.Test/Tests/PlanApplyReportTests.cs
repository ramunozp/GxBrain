using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Guided;
using GxBrain.Core.Localization;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin.ReadOnlyGuide;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class PlanApplyReportTests
    {
        [TestCase("es")]
        [TestCase("en")]
        [TestCase("pt")]
        public void DosObjetosAplicados_NombraLosDos(string lang)
        {
            var r = new PlanApplyReport();
            r.Applied("Uno");
            r.Applied("Dos");
            Assert.That(r.AllApplied, Is.True);
            Assert.That(r.Message(lang), Does.Contain("Uno · Dos").And.Contain("2 "));
            Assert.That(r.Message(lang), Does.Not.Contain("set_part_content"));
        }

        // Antes ganaba el último: "rechazado, no se modificó nada" con un objeto ya escrito, o al revés.
        [TestCase(true)]
        [TestCase(false)]
        public void UnoAplicadoYOtroRechazado_InformaLosDos(bool appliedFirst)
        {
            var r = new PlanApplyReport();
            if (appliedFirst) { r.Applied("Uno"); r.Rejected("Dos"); } else { r.Rejected("Dos"); r.Applied("Uno"); }
            Assert.That(r.AllApplied, Is.False, "el plan no quedó aplicado entero");
            Assert.That(r.Partial, Is.True);
            Assert.That(r.Message("es"), Does.Contain("1 objeto(s): Uno").And.Contain("sin cambios: Dos"));
        }

        [Test]
        public void UnoAplicadoYOtroConError_MuestraElErrorEnUnaLinea()
        {
            var r = new PlanApplyReport();
            r.Applied("Uno");
            r.Failed("Dos", "línea 1\r\nlínea 2");
            Assert.That(r.AllApplied, Is.False);
            Assert.That(r.Message("es"), Does.Contain("no se aplicó Dos: línea 1 línea 2"));
        }

        private static ToolCallEntry Action(string name, string type, string tool = "update_object_property")
        {
            var p = new Dictionary<string, object> { ["objectName"] = name };
            if (type != null) p["objectType"] = type;
            return new ToolCallEntry { Tool = tool, Parameters = p };
        }

        private static string Step(string lang, double seconds, params ToolCallEntry[] actions) =>
            Msg.AppliedObjectsStep(lang, TouchedTargets.Of(actions), seconds);

        [TestCase("es", "objeto(s)", "atributo(s)")]
        [TestCase("en", "object(s)", "attribute(s)")]
        [TestCase("pt", "objeto(s)", "atributo(s)")]
        public void Paso_SeparaObjetosYAtributos(string lang, string objects, string attributes)
        {
            var trn = Action("A", "Transaction", "create_object");
            var att = Action("X", "Attribute");
            Assert.That(Step(lang, 7, trn, Action("B", "Procedure"), att),
                Is.EqualTo($"2 {objects}: A · B · 1 {attributes}: X · 7 s"));
            Assert.That(Step(lang, 7, trn), Is.EqualTo($"1 {objects}: A · 7 s"));
            Assert.That(Step(lang, 3, att), Is.EqualTo($"1 {attributes}: X · 3 s"));
        }

        [Test]
        public void Paso_MasDeOchoPorGrupo_RecortaNombresYCuentaTodos()
        {
            var actions = Enumerable.Range(1, 9).Select(i => Action("O" + i, "Procedure"))
                .Concat(Enumerable.Range(1, 10).Select(i => Action("T" + i, "Attribute"))).ToArray();
            Assert.That(Step("es", 1, actions), Is.EqualTo(
                "9 objeto(s): O1 · O2 · O3 · O4 · O5 · O6 · O7 · O8 … · " +
                "10 atributo(s): T1 · T2 · T3 · T4 · T5 · T6 · T7 · T8 … · 1 s"));
        }

        [Test]
        public void Paso_MismoNombreComoObjetoYAtributo_CuentaEnLosDos()
        {
            Assert.That(Step("es", 1, Action("Total", "Procedure"), Action("Total", "Attribute")),
                Is.EqualTo("1 objeto(s): Total · 1 atributo(s): Total · 1 s"));
        }

        [Test]
        public void Paso_SinTipo_AtributoQueAgregaElPlan()
        {
            var add = Action("Trn", "Transaction", "add_transaction_attribute");
            add.Parameters["attributeName"] = "TrnTotal";
            Assert.That(Step("es", 1, add, Action("TrnTotal", null)),
                Is.EqualTo("1 objeto(s): Trn · 1 atributo(s): TrnTotal · 1 s"));
        }

        [TestCase("es", "1 atributo(s): X", "sin cambios: Dos")]
        [TestCase("en", "1 attribute(s): X", "Dos")]
        [TestCase("pt", "1 atributo(s): X", "Dos")]
        public void ConDiferencias_AtributoAplicadoYObjetoRechazado(string lang, string applied, string rejected)
        {
            var att = Action("X", "Attribute");
            var plan = new[] { att, Action("Dos", "Procedure") };
            var r = new PlanApplyReport(plan);
            att.Parameters["objectType"] = "Procedure"; // la agrupación puede reescribir el tipo
            r.Applied(new[] { att });
            r.Rejected("Dos");
            Assert.That(r.Partial, Is.True);
            Assert.That(r.Message(lang), Does.Contain(applied).And.Contain(rejected));
            Assert.That(r.Message(lang), Does.Not.Contain("objeto(s): X").And.Not.Contain("object(s): X"));
        }

        [Test]
        public void GuiaSoloLectura_CuentaAtributosAparte()
        {
            var actions = new[] { Action("Uno", "Procedure"), Action("X", "Attribute") };
            var missing = actions.Select(a => new KeyValuePair<GuidedCheck, string>(new GuidedCheck
            {
                Kind = "property_value", ObjectName = (string)a.Parameters["objectName"],
                ObjectType = (string)a.Parameters["objectType"]
            }, "falta")).ToList();
            var grouped = GuidedReviewGrouping.Group(actions, missing, "es");
            Assert.That(grouped.PendingObjects, Is.EqualTo(1));
            Assert.That(grouped.PendingAttributes, Is.EqualTo(1));
            Assert.That(GuidedReadOnlyTexts.ReviewPendingObjects("es", 1, 1), Does.Contain("1 objeto(s) y 1 atributo(s)"));
            Assert.That(GuidedReadOnlyTexts.PhaseLine("es", 1, 2, 0, 1), Does.Contain("· 1 atributo(s) para hacer"));
        }

        [Test]
        public void NadaEscrito_NoHayInforme()
        {
            var r = new PlanApplyReport();
            r.Rejected("Uno");
            r.Failed("Dos", "x");
            Assert.That(r.Message("es"), Is.Null);
            Assert.That(r.AllApplied || r.Partial, Is.False);
        }
    }
}
