using GxBrain.Core.Localization;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Mensajes de solo lectura y de revisión de la guía (Msg).</summary>
    [TestFixture]
    public class GuidedMessagesTests
    {
        private static readonly string[] Languages = { "es", "en", "pt" };

        [Test]
        public void TodosLosMensajes_TresIdiomasNoVacios()
        {
            foreach (var lang in Languages)
            {
                Assert.That(Msg.ReadOnlyNotice(lang), Is.Not.Null.And.Not.Empty, "aviso " + lang);
                Assert.That(Msg.ReadOnlyQuestion(lang), Is.Not.Null.And.Not.Empty, "pregunta " + lang);
                Assert.That(Msg.GuideReviewNote(lang), Is.Not.Null.And.Not.Empty, "encabezado " + lang);
                Assert.That(Msg.GuideAskForReview(lang), Is.Not.Null.And.Not.Empty, "cierre " + lang);
                Assert.That(Msg.ReviewComplete(lang), Is.Not.Null.And.Not.Empty, "revisión completa " + lang);
                Assert.That(Msg.ReviewPending(lang, 3), Is.Not.Null.And.Not.Empty, "revisión con pendientes " + lang);
            }
        }

        [Test]
        public void Pregunta_TieneLasDosOpcionesYElComandoDeTerminal()
        {
            var q = Msg.ReadOnlyQuestion("es");
            Assert.That(q, Does.Contain("config set readonly false"));
            Assert.That(q, Does.Contain("guiado").IgnoreCase);
        }

        [Test]
        public void Aviso_DiceQueNoEscribeNada()
        {
            Assert.That(Msg.ReadOnlyNotice("es"), Does.Contain("Solo lectura").IgnoreCase);
            Assert.That(Msg.ReadOnlyNotice("es"), Does.Contain("no escribo nada"));
        }

        [Test]
        public void RevisionConPendientes_IndicaLaCantidad()
        {
            Assert.That(Msg.ReviewPending("es", 3), Does.Contain("3"));
        }

        [Test]
        public void Espanol_SinVoseo()
        {
            var all = Msg.ReadOnlyNotice("es") + " " + Msg.ReadOnlyQuestion("es") + " " + Msg.GuideReviewNote("es") + " " +
                      Msg.GuideAskForReview("es") + " " + Msg.ReviewComplete("es") + " " + Msg.ReviewPending("es", 2);
            Assert.That(all.Trim().Split(new[] { " " }, System.StringSplitOptions.None).Length, Is.GreaterThan(6));
            Assert.That(Msg.ReadOnlyQuestion("es"), Is.Not.Empty);
            foreach (var bad in new[] { "podés", "tenés", "fijate", "decime", "avisame", "querés", "sabés" })
                Assert.That(all.ToLowerInvariant(), Does.Not.Contain(bad), bad);
        }
    }
}
