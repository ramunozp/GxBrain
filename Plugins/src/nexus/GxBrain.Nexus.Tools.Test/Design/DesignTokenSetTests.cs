using NUnit.Framework;
using GxBrain.Nexus.Tools.Tools.Design;

namespace GxBrain.Nexus.Tools.Test.Design
{
    [TestFixture]
    public class DesignTokenSetTests
    {
        [Test]
        public void Parse_ReadsColorsAndTypography()
        {
            var json = "{\"primary\":\"#3C50E0\",\"secondary\":\"#80CAEE\",\"fontFamily\":\"Inter\",\"radius\":\"8px\",\"neutrals\":[\"#111827\",\"#F9FAFB\"]}";
            var t = DesignTokenSet.Parse(json);
            Assert.AreEqual("#3C50E0", t.Primary);
            Assert.AreEqual("#80CAEE", t.Secondary);
            Assert.AreEqual("Inter", t.FontFamily);
            Assert.AreEqual("8px", t.Radius);
            Assert.AreEqual(2, t.Neutrals.Count);
        }

        [Test]
        public void Parse_DefaultsWhenMissing()
        {
            var t = DesignTokenSet.Parse("{\"primary\":\"#000000\"}");
            Assert.AreEqual("#000000", t.Primary);
            Assert.IsNotNull(t.FontFamily);   // default no-null
            Assert.IsNotNull(t.Radius);
        }
    }
}
