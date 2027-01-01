using System.Linq;
using GxBrain.Nexus.Tools.Tools.Parts;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Orden de los textos de tipo que se prueban para enlazar un built-in (ver AddSdtVariableTool).</summary>
    [TestFixture]
    public class BuiltInTypeTextsTests
    {
        [TestCase("Messages", true)]
        [TestCase("messages", true)]
        [TestCase("Messages.Message", false)]
        [TestCase("MiSDT", false)]
        public void SoloMessagesYaEsColeccion(string sdtName, bool esperado)
            => Assert.That(AddSdtVariableTool.BuiltInTypeTexts.IsCollectionType(sdtName), Is.EqualTo(esperado));

        [Test]
        public void SinModulo_ProbaGeneXusCommonCommonYSinModulo()
        {
            var textos = AddSdtVariableTool.BuiltInTypeTexts.Candidates("Messages", null).ToList();
            Assert.That(textos, Is.EqualTo(new[] { "Messages, GeneXus.Common", "Messages, Common", "Messages" }));
        }

        [Test]
        public void ConModuloPedido_EsElPrimeroYNoSeRepite()
        {
            var textos = AddSdtVariableTool.BuiltInTypeTexts.Candidates("Messages.Message", "Common").ToList();
            Assert.That(textos, Is.EqualTo(new[] { "Messages.Message, Common", "Messages.Message, GeneXus.Common", "Messages.Message" }));

            var conDefault = AddSdtVariableTool.BuiltInTypeTexts.Candidates("Messages", "GeneXus.Common").ToList();
            Assert.That(conDefault, Is.EqualTo(new[] { "Messages, GeneXus.Common", "Messages, Common", "Messages" }));
        }
    }
}
