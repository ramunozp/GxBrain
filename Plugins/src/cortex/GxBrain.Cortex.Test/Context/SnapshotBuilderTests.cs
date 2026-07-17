using System.Linq;
using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class SnapshotBuilderTests
    {
        [Test]
        public void Build_ProducesOneEntryPerObject_WithNameTypeAndSignature()
        {
            var objs = new[]
            {
                new KbObjectInfo("A", "Transaction", "Sales", new[] { "B" }),
                new KbObjectInfo("B", "Procedure",   "Sales")
            };

            var entries = SnapshotBuilder.Build(objs);

            Assert.That(entries.Select(e => e.Name), Is.EquivalentTo(new[] { "A", "B" }));
            Assert.That(entries.All(e => !string.IsNullOrEmpty(e.Signature)), Is.True);
        }

        [Test]
        public void Signature_ChangesWhenReferencesChange()
        {
            var a1 = new KbObjectInfo("A", "Transaction", "Sales", new[] { "B" });
            var a2 = new KbObjectInfo("A", "Transaction", "Sales", new[] { "B", "C" });

            Assert.That(SnapshotBuilder.Signature(a1), Is.Not.EqualTo(SnapshotBuilder.Signature(a2)));
        }
    }
}
