using NUnit.Framework;
using GxBrain.Nexus.Tools.Tools.Design;

namespace GxBrain.Nexus.Tools.Test.Design
{
    [TestFixture]
    public class DesignManifestTests
    {
        [Test]
        public void RoundTrip_PreservesData()
        {
            var tokens = DesignTokenSet.Parse("{\"primary\":\"#3C50E0\"}");
            var m = DesignManifest.Build("DSO_TailAdmin", "https://demo.tailadmin.com/", "BootstrapV5", tokens);
            string json = m.ToJson();
            var back = DesignManifest.FromJson(json);
            Assert.AreEqual("DSO_TailAdmin", back.Name);
            Assert.AreEqual("BootstrapV5", back.BaseStyle);
            Assert.IsTrue(back.Classes.Count > 0);
        }
    }
}
