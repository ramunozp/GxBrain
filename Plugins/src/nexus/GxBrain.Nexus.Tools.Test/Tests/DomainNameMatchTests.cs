using GxBrain.Nexus.Tools.Tools.Domains;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class DomainNameMatchTests
    {
        [TestCase("Etapa", true)]
        [TestCase("Ventas.Etapa", true)]
        [TestCase("ventas.etapa", true)]
        [TestCase("Domain:Ventas.Etapa", true)]
        [TestCase("Otro.Etapa", false)]
        [TestCase("Ventas", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void DominioConOSinModulo(string requested, bool expected)
            => Assert.That(AttributePropertyNames.NamesDomain(requested, "Etapa", "Ventas.Etapa"), Is.EqualTo(expected));
    }
}
