using System;
using GxBrain.Nexus.Plugin;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    [TestFixture]
    public class ValidatedPlanFreshnessTests
    {
        private static readonly DateTime Captured = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        [Test]
        public void SinEscriturasYDentroDelPlazoEstaVigente()
        {
            var freshness = new ValidatedPlanFreshness(5, Captured);

            Assert.That(freshness.IsFresh(5, Captured.AddMinutes(9)), Is.True);
            Assert.That(freshness.StaleReason(5, Captured), Is.Null);
        }

        [Test]
        public void UnaEscrituraPosteriorObligaARevalidar()
        {
            var freshness = new ValidatedPlanFreshness(5, Captured);

            Assert.That(freshness.IsFresh(6, Captured.AddSeconds(1)), Is.False);
        }

        [Test]
        public void AlCumplirseElPlazoObligaARevalidar()
        {
            var freshness = new ValidatedPlanFreshness(5, Captured);

            Assert.That(freshness.IsFresh(5, Captured + ValidatedPlanFreshness.MaxAge), Is.False);
        }

        [Test]
        public void ElContadorAvanzaConCadaEscritura()
        {
            var counter = new KbWriteCounter();
            var freshness = new ValidatedPlanFreshness(counter.Current, Captured);

            counter.Increment();

            Assert.That(counter.Current, Is.EqualTo(1));
            Assert.That(freshness.IsFresh(counter.Current, Captured), Is.False);
        }
    }
}
