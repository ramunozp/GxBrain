using System;
using GxBrain.Memory.SqlServer;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class ApiKeyProtectorTests
    {
        [Test]
        public void Protect_NoDejaLaClaveVisible_YSeRecupera()
        {
            var stored = ApiKeyProtector.Protect("clave-de-prueba-ñ");

            Assert.That(ApiKeyProtector.IsProtected(stored), Is.True);
            Assert.That(stored, Does.Not.Contain("clave-de-prueba"));
            Assert.That(ApiKeyProtector.Unprotect(stored), Is.EqualTo("clave-de-prueba-ñ"));
        }

        [Test]
        public void Unprotect_TextoPlanoAnterior_SeDevuelveIgual()
        {
            Assert.That(ApiKeyProtector.IsProtected("clave-vieja"), Is.False);
            Assert.That(ApiKeyProtector.Unprotect("clave-vieja"), Is.EqualTo("clave-vieja"));
        }

        [Test]
        public void Protect_Vacia_QuedaVacia()
        {
            Assert.That(ApiKeyProtector.Protect(""), Is.Empty);
            Assert.That(ApiKeyProtector.Protect(null), Is.Empty);
        }

        [Test]
        public void Unprotect_ValorDanado_Lanza()
        {
            Assert.Throws<FormatException>(() => ApiKeyProtector.Unprotect(ApiKeyProtector.Prefix + "%%%"));
        }
    }
}
