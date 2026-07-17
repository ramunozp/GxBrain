using System.Linq;
using NUnit.Framework;
using GxBrain.Nexus.Tools.Tools.Design;

namespace GxBrain.Nexus.Tools.Test.Design
{
    [TestFixture]
    public class DesignCatalogTests
    {
        [Test]
        public void Catalog_HasGxBrainClasses()
        {
            var names = DesignCatalog.Specs.Select(s => s.Name).ToList();
            foreach (var expected in new[] { "GxbButtonPrimary", "GxbCard", "GxbTitle" })
                Assert.IsTrue(names.Contains(expected), $"falta clase {expected}");
        }

        [Test]
        public void EverySpec_HasDsoBodyAndRegion()
        {
            foreach (var s in DesignCatalog.Specs)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(s.DsoBody), $"{s.Name} sin DsoBody");
                Assert.IsFalse(string.IsNullOrWhiteSpace(s.Region), $"{s.Name} sin Region");
            }
            Assert.IsTrue(DesignCatalog.Specs.Any(s => s.DsoBody.Contains("$colors.")), "alguna clase debe referenciar un token DSO");
        }

        [Test]
        public void BuildClasses_ReturnsUsageAndPreview()
        {
            var classes = DesignCatalog.BuildClasses();
            Assert.AreEqual(DesignCatalog.Specs.Count, classes.Count);
            var btn = classes.First(c => c.Name == "GxbButtonPrimary");
            Assert.IsNotEmpty(btn.Usage);
            Assert.IsTrue(btn.CssPreview.Contains(".GxbButtonPrimary"));
            Assert.IsTrue(btn.CssPreview.Contains("$colors.primary"));
        }
    }
}
