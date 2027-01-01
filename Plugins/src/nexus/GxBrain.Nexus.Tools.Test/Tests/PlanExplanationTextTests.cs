using System.Collections.Generic;
using GxBrain.Core.Tools;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>La cabecera del resumen de un plan no afirma validación que no hubo.</summary>
    [TestFixture]
    public class PlanExplanationTextTests
    {
        [Test]
        public void SinDryRun_NoAfirmaValidacion()
        {
            var texto = PlanExplanationText.Header(false, new List<string> { "Trn", "Mod" }, "Transaction");
            Assert.That(texto, Does.Contain("por validar"));
            Assert.That(texto, Does.Not.Contain("validado"));
            Assert.That(texto, Does.Not.Contain("contra GeneXus"));
        }

        [Test]
        public void ConDryRun_MantieneElTextoDeValidado()
        {
            var texto = PlanExplanationText.Header(true, new List<string> { "Trn" }, "Transaction");
            Assert.That(texto, Is.EqualTo("Plan validado y corregido contra GeneXus — Trn (Transaction)."));
        }

        [Test]
        public void SinObjetosNiTipo_SoloLaFrase()
        {
            Assert.That(PlanExplanationText.Header(true, null, null), Is.EqualTo("Plan validado y corregido contra GeneXus."));
        }
    }
}
