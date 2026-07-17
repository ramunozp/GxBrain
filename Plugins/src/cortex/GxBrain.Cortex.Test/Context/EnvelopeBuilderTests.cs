using System.Linq;
using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class EnvelopeBuilderTests
    {
        [Test]
        public void Build_ArmaMarkdown_YMetadataPorSeccion()
        {
            var env = EnvelopeBuilder.Build("Factura", new ContextAssemblyInput
            {
                SystemPrompt = "LEY: responder en JSON",
                KbManifestSummary = "Total objetos: 3.",
                ObjectContent = "Objeto en foco: Factura",
                Rag = null,
                History = null
            });

            Assert.That(env.DetectedObject, Is.EqualTo("Factura"));
            Assert.That(env.Markdown, Does.Contain("LEY: responder en JSON"));
            Assert.That(env.Markdown, Does.Contain("Objeto en foco: Factura"));
            Assert.That(env.TotalBytes, Is.GreaterThan(0));
            Assert.That(env.TotalTokensEstim, Is.GreaterThan(0));

            var law = env.Sections.First(s => s.Name == "law");
            var rag = env.Sections.First(s => s.Name == "rag");
            Assert.That(law.Present, Is.True);
            Assert.That(law.Bytes, Is.GreaterThan(0));
            Assert.That(rag.Present, Is.False);   // sección ausente → present:false
            Assert.That(rag.Bytes, Is.EqualTo(0));
        }

        [Test]
        public void Build_SerializaJson_ConCamposEsperados()
        {
            var env = EnvelopeBuilder.Build("X", new ContextAssemblyInput { SystemPrompt = "ley" });
            var json = env.ToJson();

            Assert.That(json, Does.Contain("\"detectedObject\""));
            Assert.That(json, Does.Contain("\"markdown\""));
            Assert.That(json, Does.Contain("\"sections\""));
            Assert.That(json, Does.Contain("\"totalTokensEstim\""));
        }
    }
}
