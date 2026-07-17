using NUnit.Framework;
using GxBrain.Nexus.Tools.Tools.Design;

namespace GxBrain.Nexus.Tools.Test.Design
{
    [TestFixture]
    public class DesignPathsTests
    {
        [Test]
        public void DesignsDir_UnderEnvWebGxBrain()
        {
            var dir = DesignPaths.DesignsDir(@"D:\KB\Env");
            Assert.AreEqual(@"D:\KB\Env\web\GxBrain\designs", dir);
        }

        [Test]
        public void ManifestFile_UsesName()
        {
            var f = DesignPaths.ManifestFile(@"D:\KB\Env", "DSO_X");
            Assert.AreEqual(@"D:\KB\Env\web\GxBrain\designs\DSO_X.json", f);
        }
    }
}
