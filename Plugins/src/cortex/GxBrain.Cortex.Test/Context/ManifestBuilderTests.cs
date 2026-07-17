using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class ManifestBuilderTests
    {
        [Test]
        public void Build_CountsByType_ByModule_AndDetectsHotspots()
        {
            var objs = new[]
            {
                new KbObjectInfo("Cust",  "Transaction", "Sales", new[] { "Country" }),
                new KbObjectInfo("Order", "Transaction", "Sales", new[] { "Cust", "Country" }),
                new KbObjectInfo("Rep",   "Procedure",   "Rpt",   new[] { "Cust" }),
                new KbObjectInfo("Country","Transaction", "Sales")
            };

            var m = ManifestBuilder.Build(objs, hotspotTop: 2);

            Assert.That(m.TotalObjects, Is.EqualTo(4));
            Assert.That(m.CountByType["Transaction"], Is.EqualTo(3));
            Assert.That(m.CountByType["Procedure"],   Is.EqualTo(1));
            Assert.That(m.CountByModule["Sales"],     Is.EqualTo(3));
            // Cust (referenciado por Order y Rep = 2) y Country (por Cust y Order = 2) son los hotspots.
            Assert.That(m.Hotspots, Is.EquivalentTo(new[] { "Cust", "Country" }));
        }
    }
}
