using System;
using GxBrain.Nexus.Tools.Login;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Login
{
    /// <summary>Usa el Credential Manager real con un target de prueba propio (se borra al terminar).</summary>
    [TestFixture]
    public class WindowsCredentialLoginStoreTests
    {
        [Test]
        public void GuardarLeerBorrar_RoundTrip()
        {
            var store = new WindowsCredentialLoginStore("GxBrain:GitHub:test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Assert.That(store.Load(), Is.Null);
                store.Save(new StoredLogin { Token = "tok-prueba", Login = "octocat", Name = "Ñandú Ünico", AvatarUrl = "https://x/y?v=4", UserId = 42 });
                var l = store.Load();
                Assert.That(l, Is.Not.Null);
                Assert.That(l.Token, Is.EqualTo("tok-prueba"));
                Assert.That(l.Login, Is.EqualTo("octocat"));
                Assert.That(l.Name, Is.EqualTo("Ñandú Ünico"));
                Assert.That(l.UserId, Is.EqualTo(42));
            }
            finally { store.Delete(); }
            Assert.That(store.Load(), Is.Null);
            Assert.DoesNotThrow(() => store.Delete(), "borrar algo inexistente no debe fallar");
        }
    }
}
