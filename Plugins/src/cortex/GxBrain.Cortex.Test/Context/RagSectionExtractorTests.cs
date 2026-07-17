using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class RagSectionExtractorTests
    {
        private const string Rag =
            "# SDT RAG\n\n## Definición\nUn SDT es...\nsegunda línea\n\n## Sintaxis\n&Var = new()\n\n## Patrón\n.Add()\n";

        [Test]
        public void ListSections_ReturnsAllHeaders()
        {
            Assert.That(RagSectionExtractor.ListSections(Rag),
                Is.EqualTo(new[] { "Definición", "Sintaxis", "Patrón" }));
        }

        [Test]
        public void Extract_ReturnsOnlyTheRequestedSection()
        {
            var s = RagSectionExtractor.Extract(Rag, "Sintaxis");
            Assert.That(s, Does.Contain("&Var = new()"));
            Assert.That(s, Does.Not.Contain("Un SDT es"));
            Assert.That(s, Does.Not.Contain(".Add()"));
        }

        [Test]
        public void Extract_ReturnsNull_WhenSectionMissing()
        {
            Assert.That(RagSectionExtractor.Extract(Rag, "NoExiste"), Is.Null);
        }
    }
}
