using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    /// <summary>Filtro de skills/RAG por versión de GeneXus (build GX16 vs GX18).</summary>
    [TestFixture]
    public class GxVersionKnowledgeTests
    {
        [TestCase("genexus-dso-rag.md")]
        [TestCase("genexus-dso.md")]
        [TestCase("genexus-apiobject-rag.md")]
        [TestCase("genexus-apiobject.md")]
        [TestCase("genexus-rewriter-rag.md")]
        [TestCase("GENEXUS-REWRITER.MD")]
        [TestCase("genexus-urlrewrite.md")]
        [TestCase("genexus-urlrewrite-rag.md")]
        public void Gx16_ExcluyeDocsDeObjetosQueNoExisten(string file)
        {
            Assert.That(GxVersionKnowledge.IsExcluded(file, gx16: true), Is.True);
            Assert.That(GxVersionKnowledge.IsExcluded(file, gx16: false), Is.False, "GX18 entrega todo");
        }

        [TestCase("genexus-transaction-rag.md")]
        [TestCase("genexus-api.md")]
        [TestCase("genexus-workwith.md")]
        [TestCase("genexus-gxtools.md")]
        public void Gx16_EntregaElResto(string file)
        {
            Assert.That(GxVersionKnowledge.IsExcluded(file, gx16: true), Is.False);
        }

#if GX16
        [Test]
        public void BuildGx16_ExcluyeDocsYAvisaLaVersion()
        {
            Assert.That(GxVersionKnowledge.IsGx16, Is.True, "los tests corren contra el build GX16");
            Assert.That(GxVersionKnowledge.IsExcluded("genexus-dso.md"), Is.True);
            Assert.That(GxVersionKnowledge.IsExcluded("genexus-transaction-rag.md"), Is.False);
            Assert.That(GxVersionKnowledge.Gx16Notice, Does.Contain("GeneXus 16"));
            Assert.That(GxVersionKnowledge.Gx16Notice, Does.Contain("create_masterpage"));
        }
#else
        [Test]
        public void BuildGx18_NoExcluyeNada()
        {
            Assert.That(GxVersionKnowledge.IsGx16, Is.False, "los tests corren contra el build GX18");
            Assert.That(GxVersionKnowledge.IsExcluded("genexus-dso.md"), Is.False);
        }
#endif
    }
}
