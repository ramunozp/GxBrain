using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class RelationGraphTests
    {
        [Test]
        public void Build_ComputesChildrenAndParents_AtFirstLevel()
        {
            var objs = new[]
            {
                new KbObjectInfo("A", "Transaction", "M", new[] { "B", "C" }),
                new KbObjectInfo("D", "Procedure",   "M", new[] { "B" }),
                new KbObjectInfo("B", "Transaction", "M"),
                new KbObjectInfo("C", "Transaction", "M")
            };

            var graph = RelationGraph.Build(objs);

            Assert.That(graph.ChildrenOf("A"), Is.EquivalentTo(new[] { "B", "C" }));
            Assert.That(graph.ParentsOf("B"),  Is.EquivalentTo(new[] { "A", "D" }));
            Assert.That(graph.ParentsOf("A"),  Is.Empty);
        }

        [Test]
        public void Build_DeduplicatesReferences_WhenNameRepeats()
        {
            // GeneXus: una Transaction y su Table comparten nombre y referencian los mismos atributos.
            var objs = new[]
            {
                new KbObjectInfo("Transaction1", "Transaction", "M", new[] { "a", "b", "c", "Master" }),
                new KbObjectInfo("Transaction1", "Table",       "M", new[] { "a", "b", "c" }),
                new KbObjectInfo("Home",         "Panel",       "M", new[] { "Transaction1" })
            };

            var graph = RelationGraph.Build(objs);

            Assert.That(graph.ChildrenOf("Transaction1"), Is.EquivalentTo(new[] { "a", "b", "c", "Master" }));
            Assert.That(graph.ParentsOf("Transaction1"),  Is.EquivalentTo(new[] { "Home" }));
        }
    }
}
