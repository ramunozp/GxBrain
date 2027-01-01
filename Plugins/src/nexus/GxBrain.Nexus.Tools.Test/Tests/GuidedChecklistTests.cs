using System.Linq;
using GxBrain.Core.Guided;
using NUnit.Framework;
using static GxBrain.Nexus.Tools.Test.Tests.GuidedPlanFixture;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Comprobaciones de lectura que salen del plan (GuidedChecklist).</summary>
    [TestFixture]
    public class GuidedChecklistTests
    {
        [Test]
        public void PlanReal_IncluyeLasComprobacionesClave()
        {
            var checks = GuidedChecklist.Build(RealPlan(), "es");

            Assert.That(checks.Any(c => c.Kind == "object_exists" && c.ObjectName == "CRM" && c.ObjectType == "Module"), "módulo CRM");
            Assert.That(checks.Any(c => c.Kind == "attribute_in_transaction" && c.ObjectName == "Vendedor" && c.Target == "VendedorNombre"), "atributo en Vendedor");
            Assert.That(checks.Any(c => c.Kind == "property_value" && c.ObjectName == "OportunidadImporte" && c.Detail == "Formula"
                                        && c.Expected == "OportunidadCantidad * OportunidadPrecio"), "fórmula de importe");
            Assert.That(checks.Any(c => c.Kind == "code_in_part" && c.ObjectName == "CerrarOportunidad" && c.Detail == "RulesPart"), "código de CerrarOportunidad");
            Assert.That(checks.Any(c => c.Kind == "subtype_in_group" && c.ObjectName == "ActividadCliente" && c.Target == "ActividadClienteId" && c.Expected == "ClienteId"), "subtipo");
            Assert.That(checks.Any(c => c.Kind == "index_exists" && c.Target == "UProductoCodigo"), "índice");
            Assert.That(checks.Any(c => c.Kind == "level_in_transaction" && c.ObjectName == "Cliente" && c.Target == "Contacto"), "nivel Contacto");
        }

        [Test]
        public void CadaComprobacion_TieneTextoEnLosTresIdiomas()
        {
            foreach (var lang in new[] { "es", "en", "pt" })
            {
                var checks = GuidedChecklist.Build(RealPlan(), lang);
                Assert.That(checks, Is.Not.Empty, lang);
                foreach (var c in checks)
                {
                    Assert.That(c.UserText, Is.Not.Null.And.Not.Empty, lang + " " + c.Kind);
                    Assert.That(c.Kind, Is.Not.Null.And.Not.Empty);
                }
            }
        }
    }
}
