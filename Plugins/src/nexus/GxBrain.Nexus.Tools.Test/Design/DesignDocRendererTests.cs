using NUnit.Framework;
using GxBrain.Nexus.Tools.Tools.Design;

namespace GxBrain.Nexus.Tools.Test.Design
{
    [TestFixture]
    public class DesignDocRendererTests
    {
        [Test]
        public void Render_ListsClassesAndUsage()
        {
            var tokens = DesignTokenSet.Parse("{}");
            var m = DesignManifest.Build("DSO_X", "http://x", "BootstrapV5", tokens);
            var md = DesignDocRenderer.Render(m);
            Assert.IsTrue(md.Contains("DSO_X"));
            Assert.IsTrue(md.Contains("Button"));
            Assert.IsTrue(md.Contains("Class ="));
        }
    }
}
