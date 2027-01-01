using GxBrain.Nexus.Plugin;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    [TestFixture]
    public class ValidatedPlanRetentionTests
    {
        [TestCase(false, false, false)] // rechazo antes de ejecutar (solo lectura, escritura en curso)
        [TestCase(true, false, false)]  // diff rechazado por el usuario
        [TestCase(true, true, true)]    // aplicado
        public void SinEscrituras_SoloSeDescartaSiSeAplico(bool success, bool applied, bool discard)
            => Assert.That(ValidatedPlanRetention.ShouldDiscard(3, 3, success, applied), Is.EqualTo(discard));

        [Test]
        public void SiSeEscribio_SeDescartaAunqueFalle()
            => Assert.That(ValidatedPlanRetention.ShouldDiscard(3, 4, false, false), Is.True);
    }
}
