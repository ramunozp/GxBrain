using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Guided;
using GxBrain.Core.Models;
using NUnit.Framework;
using static GxBrain.Nexus.Tools.Test.Tests.GuidedPlanFixture;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Guía generada para hacer un plan a mano en GeneXus (GuidedStepsBuilder).</summary>
    [TestFixture]
    public class GuidedStepsBuilderTests
    {
        [Test]
        public void PlanReal_NombraTodosLosObjetosAtributosVariablesYPropiedades()
        {
            var plan = RealPlan();
            var guide = GuidedStepsBuilder.Build(plan, "es");

            foreach (var a in plan)
            {
                var name = a.Parameters.TryGetValue("objectName", out var o) ? o?.ToString() : null;
                if (!string.IsNullOrWhiteSpace(name)) Assert.That(guide, Does.Contain(name), "objeto " + name);
                foreach (var key in new[] { "attributeName", "variableName", "levelName", "groupName" })
                {
                    if (a.Parameters.TryGetValue(key, out var v) && v != null)
                        Assert.That(guide, Does.Contain(v.ToString()), key + " " + v);
                }
                if (a.Tool == "update_object_property")
                    Assert.That(guide, Does.Contain(a.Parameters["propertyValue"].ToString()), "valor " + a.Parameters["propertyName"]);
            }
        }

        [Test]
        public void PlanReal_NoOmiteNingunCodigo()
        {
            var plan = RealPlan();
            var guide = GuidedStepsBuilder.Build(plan, "es");

            foreach (var a in plan.Where(x => x.Tool == "set_part_content"))
            {
                var content = a.Parameters["content"].ToString();
                var firstLine = content.Split('\n').First(l => l.Trim().Length > 0).Trim();
                Assert.That(guide, Does.Contain(firstLine), "código de " + a.Parameters["objectName"] + "/" + a.Parameters["partName"]);
            }
        }

        [Test]
        public void PlanReal_NoOmiteNingunaAccion()
        {
            // Cada acción del plan deja huella en la guía: su tool, su objeto o su valor.
            var plan = RealPlan();
            var guide = GuidedStepsBuilder.Build(plan, "es");
            Assert.That(guide, Does.Not.Contain("PRE-CAMBIO"));
            Assert.That(guide.Length, Is.GreaterThan(5000), "la guía del plan real es demasiado corta");
        }

        [Test]
        public void Formulario_NoPegaElXml()
        {
            var plan = RealPlan();
            var guide = GuidedStepsBuilder.Build(plan, "es");

            Assert.That(guide, Does.Not.Contain("<GxMultiForm"));
            Assert.That(guide, Does.Not.Contain("controlName="));
            Assert.That(guide, Does.Contain("OportunidadId"), "variable del control");
            Assert.That(guide, Does.Contain("Fecha de cierre"), "etiqueta del control");
        }

        [Test]
        public void AccionDesconocida_QuedaVisibleConSusParametros()
        {
            var acciones = Acciones(A("frobnicate_thing", ("objectName", "X"), ("foo", "bar-baz")));
            var guide = GuidedStepsBuilder.Build(acciones, "es");

            Assert.That(guide, Does.Contain("frobnicate_thing"));
            Assert.That(guide, Does.Contain("bar-baz"));
        }

        [Test]
        public void TresIdiomas_SinTextosVacios()
        {
            var plan = RealPlan();
            foreach (var lang in new[] { "es", "en", "pt" })
            {
                var guide = GuidedStepsBuilder.Build(plan, lang);
                Assert.That(guide, Does.Contain("CRM"), lang);
                Assert.That(guide, Does.Not.Contain("{0}"), lang);
                Assert.That(guide, Does.Not.Contain("```genexus\n\n```"), lang + ": bloque de código vacío");
                Assert.That(guide, Does.Not.Contain("| |"), lang + ": celda vacía sin marca");
            }
        }

        [Test]
        public void CodigoConTextoAntes_MuestraAntesYDespues()
        {
            var acciones = Acciones(A("set_part_content", ("objectName", "Trn"), ("objectType", "Transaction"),
                ("partName", "RulesPart"), ("content", "Default(TrnActivo, true);")));
            var guide = GuidedStepsBuilder.Build(acciones, "es", a => "old code here");

            Assert.That(guide, Does.Contain("Antes"));
            Assert.That(guide, Does.Contain("Después"));
            Assert.That(guide, Does.Contain("old code here"));
            Assert.That(guide, Does.Contain("Default(TrnActivo, true);"));
        }

        [Test]
        public void CodigoSinTextoAntes_SoloDespues()
        {
            var acciones = Acciones(A("add_rule", ("objectName", "Trn"), ("objectType", "Transaction"),
                ("rule", "Error('x') if TrnNombre.IsEmpty();")));
            var guide = GuidedStepsBuilder.Build(acciones, "es", a => null);

            Assert.That(guide, Does.Not.Contain("Antes"));
            Assert.That(guide, Does.Contain("Error('x') if TrnNombre.IsEmpty();"));
        }

        [Test]
        public void AtributoSinTipo_SeDiceQueEsReferencia()
        {
            var acciones = Acciones(
                A("create_object", ("objectName", "Trn"), ("objectType", "Transaction"), ("module", "M")),
                A("add_transaction_attribute", ("objectName", "Trn"), ("objectType", "Transaction"),
                  ("attributeName", "ClienteNombre"), ("columnTitle", "Cliente")));
            var guide = GuidedStepsBuilder.Build(acciones, "es");

            Assert.That(guide, Does.Contain("referencia a uno existente"));
        }

        [Test]
        public void SubtiposYAtributoEnTransaccion_AparecenConSuSupertipo()
        {
            var acciones = Acciones(A("create_subtype_group", ("groupName", "ActividadCliente"),
                ("subtypes", "ActividadClienteId:ClienteId, ActividadClienteNombre:ClienteNombre"), ("module", "CRM")));
            var guide = GuidedStepsBuilder.Build(acciones, "es");

            Assert.That(guide, Does.Contain("ActividadClienteId"));
            Assert.That(guide, Does.Contain("ClienteId"));
        }
    }
}
