using System;
using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using GxBrain.Core.Formatting;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>
    /// Ejecuta renderMd de la página real del panel en el mismo motor (control WebBrowser en modo IE11):
    /// de paso detecta sintaxis que ese motor no acepte.
    /// </summary>
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class GxBrainBlockHtmlTests
    {
        private WebBrowser _browser;

        [OneTimeSetUp]
        public void CargarPanel()
        {
            var builder = Assembly.Load("GxBrain.Nexus.Panel").GetType("GxBrain.Nexus.Panel.IeChatHtmlBuilder", true);
            var html = (string)builder.GetMethod("Build").Invoke(null, new object[] { "[]", "" });

            _browser = new WebBrowser { ScriptErrorsSuppressed = true };
            _browser.DocumentText = html;
            var reloj = Stopwatch.StartNew();
            while (_browser.ReadyState != WebBrowserReadyState.Complete && reloj.Elapsed < TimeSpan.FromSeconds(30))
                Application.DoEvents();
            Assert.That(_browser.ReadyState, Is.EqualTo(WebBrowserReadyState.Complete));
        }

        [OneTimeTearDown]
        public void Cerrar() => _browser?.Dispose();

        // El motor devuelve las clases con o sin comillas según cómo se armó el HTML: aquí llega la cadena tal cual.
        private string Render(string text) => _browser.Document.InvokeScript("renderMd", new object[] { text }) as string;

        [Test]
        public void Accion_UnaCajaConUnaFilaPorPaso_YTextoEscapado()
        {
            var html = Render(GxBrainBlocks.Action("escribí <x>", new[] { GxBrainBlocks.Working("guardando"), GxBrainBlocks.Done("listo"), GxBrainBlocks.Failed("falló") }));

            Assert.That(html, Does.Contain("gxb-action"));
            Assert.That(html, Does.Contain("GXBRAIN EN ACCIÓN ▸ escribí &lt;x&gt;"));
            Assert.That(html, Does.Contain("gxb-working").And.Contain("gxb-done").And.Contain("gxb-failed"));
            Assert.That(html, Does.Not.Contain(GxBrainBlocks.ActionRail));
        }

        [Test]
        public void Respuesta_SinRieles_YConElCodigoComoCodigo()
        {
            var html = Render(GxBrainBlocks.Answer("PLAN", "Crear objeto\n```\nEvent\nEndEvent\n```\nFin"));

            Assert.That(html, Does.Contain("gxb-answer").And.Contain("PLAN").And.Contain("<pre><code>"));
            Assert.That(Regex.IsMatch(html, "[┏┃┗]"), Is.False, html);
        }

        [Test]
        public void PreguntaYPensando_TienenSuCaja()
        {
            var html = Render(GxBrainBlocks.Thinking("idea") + "\n" + GxBrainBlocks.Question("¿Apruebas?"));

            Assert.That(html, Does.Contain("gxb-thinking").And.Contain("gxb-question").And.Contain("Pregunta para ti"));
            Assert.That(Regex.IsMatch(html, "[┌┆└╔║╚]"), Is.False, html);
        }

        [Test]
        public void SinBloques_OEnBloqueDeCodigo_NoSeTransforma()
        {
            Assert.That(Render("hola\n\nchao"), Is.EqualTo("<p>hola</p><p>chao</p>"));
            Assert.That(Render("```\n┏━ ejemplo\n```"), Does.Not.Contain("gxb"));
        }
    }
}
