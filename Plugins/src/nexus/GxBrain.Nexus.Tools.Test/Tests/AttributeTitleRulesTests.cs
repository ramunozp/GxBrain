using GxBrain.Nexus.Tools.Tools.Transaction;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Títulos de un atributo nuevo: columnTitle también fija la etiqueta del formulario.</summary>
    [TestFixture]
    public class AttributeTitleRulesTests
    {
        [Test]
        public void ColumnTitleDado_FijaColumnaYEtiquetaDeFormulario()
        {
            var r = AddTransactionAttributeTool.TitleRules.Resolve("Precio acordado", "PrecioAcordado");
            Assert.That(r.columnTitle, Is.EqualTo("Precio acordado"));
            Assert.That(r.setContextualTitle, Is.True);
        }

        [Test]
        public void SinColumnTitle_NoTocaLaEtiquetaDeFormulario()
        {
            var r = AddTransactionAttributeTool.TitleRules.Resolve(null, "PrecioAcordado");
            Assert.That(r.columnTitle, Is.EqualTo("PrecioAcordado"));
            Assert.That(r.setContextualTitle, Is.False);

            var vacio = AddTransactionAttributeTool.TitleRules.Resolve("   ", "PrecioAcordado");
            Assert.That(vacio.setContextualTitle, Is.False);
        }
    }
}
