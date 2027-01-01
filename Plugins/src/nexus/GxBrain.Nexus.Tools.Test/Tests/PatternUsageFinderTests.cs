using System.Linq;
using GxBrain.Nexus.Tools.Tools.Patterns;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    // Búsqueda de usos en el XML de una instancia: sin SDK ni IDE.
    [TestFixture]
    public class PatternUsageFinderTests
    {
        private const string Xml =
            "<instance xmlns=\"http://schemas.genexus.com/Patterns/Instance\" name=\"WorkWithPlusCliente\">" +
              "<level name=\"Cliente\"><selection>" +
                "<gridAttribute attribute=\"adbb33c9-0906-4971-833c-998de27e0676-ClienteEmail\"/>" +
                "<gridAttribute attribute=\"ClienteEmailAlternativo\"/>" +
                "<filter condition=\"ClienteEmail like &amp;Texto when not &amp;Texto.IsEmpty()\"/>" +
                "<userAction name=\"Enviar\">Call(EnviarCorreo, ClienteEmail)</userAction>" +
              "</selection></level>" +
            "</instance>";

        [Test]
        public void Find_PalabraCompleta_EnReferenciasCondicionesYTexto()
        {
            var r = PatternUsageFinder.Find(Xml, "clienteemail", 50);

            Assert.That(r.Select(m => m.elementType), Is.EqualTo(new[] { "gridAttribute", "filter", "userAction" }));
            Assert.That(r[1].field, Is.EqualTo("condition"));
            Assert.That(r[2].field, Is.EqualTo("(texto)"));
        }

        [Test]
        public void Find_Path_SirveParaLeerElElemento()
        {
            var m = PatternUsageFinder.Find(Xml, "ClienteEmailAlternativo", 50).Single();

            Assert.That(m.path, Is.EqualTo("/instance/level/selection/gridAttribute[2]"));
            var node = PatternXmlTree.Build(Xml, m.path, 5, 10);
            Assert.That(node.Error, Is.Null);
            Assert.That(node.Root.attributes["attribute"], Is.EqualTo("ClienteEmailAlternativo"));
        }

        [TestCase("&Texto", 1)]
        [TestCase("Texto", 1)]
        [TestCase("Cliente", 1)]
        [TestCase("NoExiste", 0)]
        [TestCase("Cliente.*", 0)]
        [TestCase("", 0)]
        public void Find_Cantidad(string name, int expected)
        {
            Assert.That(PatternUsageFinder.Find(Xml, name, 50).Count, Is.EqualTo(expected));
        }

        [Test]
        public void Find_RespetaElMaximo()
        {
            Assert.That(PatternUsageFinder.Find(Xml, "ClienteEmail", 2).Count, Is.EqualTo(2));
        }
    }
}
