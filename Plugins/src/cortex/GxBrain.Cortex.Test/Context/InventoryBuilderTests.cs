using System.Linq;
using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class InventoryBuilderTests
    {
        [Test]
        public void Build_ReturnsItemsSortedByName_PreservingTypeAndModule()
        {
            var objs = new[]
            {
                new KbObjectInfo("Zeta",  "Procedure",   "Mod2"),
                new KbObjectInfo("Alpha", "Transaction", "Mod1")
            };

            var inv = InventoryBuilder.Build(objs);

            Assert.That(inv.Select(i => i.Name), Is.EqualTo(new[] { "Alpha", "Zeta" }));
            var alpha = inv.First(i => i.Name == "Alpha");
            Assert.That(alpha.Type, Is.EqualTo("Transaction"));
            Assert.That(alpha.Module, Is.EqualTo("Mod1"));
        }
    }
}
