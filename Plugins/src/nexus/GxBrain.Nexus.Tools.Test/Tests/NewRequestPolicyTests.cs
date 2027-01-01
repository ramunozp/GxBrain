using GxBrain.Core.Tools;
using NUnit.Framework;
using static GxBrain.Nexus.Tools.Test.Tests.GuidedPlanFixture;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Límite de pedido: get_context con newRequest vacía lo creado en el pedido anterior (NewRequestPolicy).</summary>
    [TestFixture]
    public class NewRequestPolicyTests
    {
        // Registro con Trn creado en el pedido anterior.
        private static CreatedObjectsRegistry RegistroConTrn()
        {
            var registry = new CreatedObjectsRegistry();
            registry.Record(Acciones(A("create_object", ("objectName", "Trn"), ("objectType", "Transaction"))), null);
            return registry;
        }

        // Una acción sobre Trn: con Trn en el registro no abre diferencias; sin registro, sí.
        private static bool AbreDiff(CreatedObjectsRegistry registry)
            => registry.RequiresDiff(Acciones(A("add_transaction_attribute", ("objectName", "Trn"),
                ("objectType", "Transaction"), ("attributeName", "TrnNombre"))));

        [Test]
        public void NewRequest_SinFasesActivas_VaciaElRegistro()
        {
            var registry = RegistroConTrn();
            Assert.That(AbreDiff(registry), Is.False, "antes: lo creado en el pedido no abre diff");

            var result = NewRequestPolicy.Apply(registry, newRequest: true, phasesActive: false);

            Assert.That(result, Is.EqualTo(NewRequestResult.Cleared));
            Assert.That(AbreDiff(registry), Is.True, "después: un pedido nuevo abre diff");
        }

        [Test]
        public void NewRequest_ConFasesActivas_NoVaciaYSeIgnora()
        {
            var registry = RegistroConTrn();

            var result = NewRequestPolicy.Apply(registry, newRequest: true, phasesActive: true);

            Assert.That(result, Is.EqualTo(NewRequestResult.IgnoredPhasesActive));
            Assert.That(AbreDiff(registry), Is.False);
        }

        [Test]
        public void SinParametro_NoVaciaNada()
        {
            var registry = RegistroConTrn();

            var result = NewRequestPolicy.Apply(registry, newRequest: false, phasesActive: false);

            Assert.That(result, Is.EqualTo(NewRequestResult.Unchanged));
            Assert.That(AbreDiff(registry), Is.False);
        }
    }
}
