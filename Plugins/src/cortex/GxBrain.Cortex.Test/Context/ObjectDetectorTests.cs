using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class ObjectDetectorTests
    {
        private static readonly string[] Inventory = { "Factura", "FacturaCliente", "Cliente" };

        [Test]
        public void Detect_FindsObjectName_InPrompt()
        {
            var found = ObjectDetector.Detect("modificá la transacción Cliente para agregar un campo", Inventory);
            Assert.That(found, Is.EqualTo("Cliente"));
        }

        [Test]
        public void Detect_PrefersLongerName_WhenAmbiguous()
        {
            var found = ObjectDetector.Detect("agregá un nivel a FacturaCliente", Inventory);
            Assert.That(found, Is.EqualTo("FacturaCliente"));
        }

        [Test]
        public void Detect_ReturnsNull_WhenNoMatch()
        {
            var found = ObjectDetector.Detect("hola, cómo estás", Inventory);
            Assert.That(found, Is.Null);
        }
    }
}
