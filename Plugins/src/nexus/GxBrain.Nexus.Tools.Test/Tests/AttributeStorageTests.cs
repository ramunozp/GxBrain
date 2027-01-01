using GxBrain.Nexus.Tools.Tools.Transaction;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class AttributeStorageTests
    {
        private static AttributeStorage A(bool? inferred, bool formula = false, bool redundant = false)
            => new AttributeStorage { IsInferred = inferred, IsFormula = formula, IsRedundant = redundant };

        [TestCase("True", "Yes")]
        [TestCase("False", "No")]
        [TestCase("Compatible", "Compatible")]
        public void NullableText_ComoEnElIde(string sdk, string expected)
            => Assert.That(AttributeStorage.NullableText(sdk), Is.EqualTo(expected));

        [Test]
        public void Summary_CuentaAlmacenadosInferidosYFormulas()
        {
            var text = AttributeStorage.Summary(new[]
                { A(false), A(true), A(false, formula: true), A(false, formula: true, redundant: true) });

            Assert.That(text, Does.Contain("2 almacenados, 1 inferidos, 1 fórmulas").And.Contain("isInferred=true"));
        }

        [Test]
        public void Summary_SinTabla_NoAfirmaNada()
            => Assert.That(AttributeStorage.Summary(new[] { A(null) }), Does.Contain("no se sabe")
                .And.Not.Contain("almacenados"));
    }
}
