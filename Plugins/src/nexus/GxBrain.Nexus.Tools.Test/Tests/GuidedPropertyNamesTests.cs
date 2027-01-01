using GxBrain.Core.Guided;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>La guía muestra el nombre que GeneXus da a cada propiedad (verificado en GX16 y GX18).</summary>
    [TestFixture]
    public class GuidedPropertyNamesTests
    {
        [TestCase("HORIZONTAL_DESCRIPTION", "Title")]
        [TestCase("VERTICAL_DESCRIPTION", "Column title")]
        [TestCase("ContextualTitle", "ContextualTitle")]
        [TestCase("Formula", "Formula")]
        [TestCase("idISBUSINESSCOMPONENT", "Business Component")]
        [TestCase("BusinessComponent", "Business Component")]
        public void MuestraNombreVisible(string interno, string visible)
        {
            Assert.AreEqual(visible, GuidedPropertyNames.Display(interno));
        }
    }
}
