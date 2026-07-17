using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class ContextAssemblerTests
    {
        [Test]
        public void Assemble_IncludesProvidedParts_WithHeaders()
        {
            var text = ContextAssembler.Assemble(new ContextAssemblyInput
            {
                SystemPrompt = "LEY: responder en JSON",
                KbManifestSummary = "300 objetos",
                UniversalRag = "# Variables RAG",
                UniversalSkill = "# Variables skill",
                Rag = "## Sintaxis SDT",
                ObjectContent = "events: ...",
                History = "msg previo"
            });

            Assert.That(text, Does.Contain("LEY: responder en JSON"));
            Assert.That(text, Does.Contain("## Mapa de la KB"));
            Assert.That(text, Does.Contain("300 objetos"));
            Assert.That(text, Does.Contain("## Referencia Universal (RAG)"));
            Assert.That(text, Does.Contain("## Guía Universal (Skills)"));
            Assert.That(text, Does.Contain("Variables RAG"));
            Assert.That(text, Does.Contain("Variables skill"));
            Assert.That(text, Does.Contain("## Contenido del objeto"));
            Assert.That(text, Does.Contain("events: ..."));
        }

        [Test]
        public void Assemble_OmitsEmptyParts()
        {
            var text = ContextAssembler.Assemble(new ContextAssemblyInput
            {
                SystemPrompt = "LEY",
                UniversalRag = null,
                UniversalSkill = null,
                Rag = null,           // sin RAG
                ObjectContent = "",   // vacío
                History = null
            });

            Assert.That(text, Does.Contain("LEY"));
            Assert.That(text, Does.Not.Contain("## Referencia Universal"));
            Assert.That(text, Does.Not.Contain("## Guía Universal"));
            Assert.That(text, Does.Not.Contain("## Referencia"));
            Assert.That(text, Does.Not.Contain("## Contenido del objeto"));
            Assert.That(text, Does.Not.Contain("## Historial"));
        }
    }
}
