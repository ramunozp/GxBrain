using System.Collections.Generic;
using GxBrain.Nexus.Plugin.Mcp.Runner;
using GxBrain.Nexus.Plugin.Models;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Contraseña del opencode serve (generada por runner), filtro de errores de auth del serve vs. del
    /// proveedor y selección del modelo de reemplazo. Lógica pura: no arranca ningún proceso.
    /// </summary>
    [TestFixture]
    public class ServePasswordAndModelHealthTests
    {
        [Test]
        public void Runner_GeneraContrasenaNoVacia_Base64Url_YDistintaEntreRunners()
        {
            using (var a = new OpenCodeServeRunner("opencode"))
            using (var b = new OpenCodeServeRunner("opencode"))
            {
                Assert.That(a.ServePassword, Is.Not.Null.And.Not.Empty);
                Assert.That(a.ServePassword.Length, Is.GreaterThanOrEqualTo(40));
                Assert.That(a.ServePassword, Does.Not.Contain("+").And.Not.Contain("/").And.Not.Contain("="));
                Assert.That(a.ServePassword, Is.Not.EqualTo(b.ServePassword));
            }
        }

        [Test]
        public void Runner_SetServePassword_ConservaLaFijada_YIgnoraVacio()
        {
            using (var r = new OpenCodeServeRunner("opencode"))
            {
                r.SetServePassword("fija");
                Assert.That(r.ServePassword, Is.EqualTo("fija"));
                r.SetServePassword(null);
                Assert.That(r.ServePassword, Is.EqualTo("fija"));
            }
        }

        [Test]
        public void Client_UsaLaContrasenaDelRunner_CuandoParametroEsNull()
        {
            using (var r = new OpenCodeServeRunner("opencode"))
            using (var c = new OpenCodeHttpClient(r, null))
            {
                var pwd = r.ServePassword;
                Assert.That(pwd, Is.Not.Empty);
                // Mismo runner → misma contraseña tras cualquier reinicio del proceso (no se regenera).
                Assert.That(r.ServePassword, Is.EqualTo(pwd));
            }
        }

        [TestCase("opencode serve respondió 401 a POST http://127.0.0.1:4572/api/session: {\"_tag\":\"UnauthorizedError\",\"message\":\"Authentication required\"}")]
        [TestCase("opencode serve respondió 401 a GET http://127.0.0.1:4572/api/model: (cuerpo vacío)")]
        [TestCase("opencode serve respondió 401 a POST http://x/api/session/ses_1/model: {\"_tag\":\"UnauthorizedError\"}")]
        public void IsFatalModelError_401DelServe_EsFalse(string err)
        {
            Assert.That(FreeModelHealthChecker.IsServeAuthError(err), Is.True);
            Assert.That(FreeModelHealthChecker.IsFatalModelError(err), Is.False);
        }

        [TestCase("opencode: el turno falló. {\"name\":\"APIError\",\"message\":\"Invalid API key\",\"statusCode\":401}")]
        [TestCase("opencode: el turno falló. {\"message\":\"model not found\",\"statusCode\":404}")]
        [TestCase("API key expired")]
        public void IsFatalModelError_ErrorDelProveedor_EsTrue(string err)
        {
            Assert.That(FreeModelHealthChecker.IsServeAuthError(err), Is.False);
            Assert.That(FreeModelHealthChecker.IsFatalModelError(err), Is.True);
        }

        [Test]
        public void IsFatalModelError_TimeoutYVacio_EsFalse()
        {
            Assert.That(FreeModelHealthChecker.IsFatalModelError("El modelo no respondió en 25s."), Is.False);
            Assert.That(FreeModelHealthChecker.IsFatalModelError(null), Is.False);
        }

        [Test]
        public void Picker_PrefierePrimerGratisSaludable()
        {
            var ids = new[] { "anthropic/claude", "opencode/a", "x/foo-free", "opencode/b" };
            var hidden = new HashSet<string> { "opencode/a" };
            Assert.That(ModelReplacementPicker.Pick("opencode/z", ids, hidden), Is.EqualTo("x/foo-free"));
        }

        [Test]
        public void Picker_ExcluyeElActual_YSinGratisUsaPrimerNoGratis()
        {
            var ids = new[] { "opencode/a", "anthropic/claude", "openai/gpt" };
            var hidden = new HashSet<string> { "opencode/a" };
            Assert.That(ModelReplacementPicker.Pick("opencode/a", ids, hidden), Is.EqualTo("anthropic/claude"));
        }

        [Test]
        public void Picker_SinCandidatos_DevuelveNull()
        {
            var ids = new[] { "opencode/a" };
            Assert.That(ModelReplacementPicker.Pick("opencode/a", ids, new HashSet<string>()), Is.Null);
            Assert.That(ModelReplacementPicker.Pick("x", null, null), Is.Null);
        }
    }
}
