using System;
using GxBrain.Nexus.Plugin;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Decisión del vencimiento de la confirmación de solo lectura.</summary>
    [TestFixture]
    public class ReadOnlyConfirmationTests
    {
        private TimeSpan _now;
        private ReadOnlyConfirmation New() => new ReadOnlyConfirmation(TimeSpan.FromMinutes(2), () => _now);

        [SetUp]
        public void SetUp() => _now = TimeSpan.Zero;

        [TestCase(true)]
        [TestCase(false)]
        public void RespuestaATiempo_NoSePierde_AunqueSeLeaDespuesDelPlazo(bool yes)
        {
            var c = New();
            _now = TimeSpan.FromSeconds(119);
            Assert.That(c.TryAnswer(yes), Is.True);
            _now = TimeSpan.FromMinutes(5);
            Assert.That(c.Wait(), Is.EqualTo((bool?)yes));
        }

        [Test]
        public void RespuestaTardia_NoSeAplica()
        {
            var c = New();
            _now = TimeSpan.FromMinutes(2);
            Assert.That(c.Remaining, Is.EqualTo(TimeSpan.Zero));
            Assert.That(c.TryAnswer(true), Is.False);
            Assert.That(c.Wait(), Is.Null);
        }

        [Test]
        public void DespuesDeResolverSinRespuesta_NoSeAcepta()
        {
            var c = New();
            c.Abandon();
            Assert.That(c.Wait(), Is.Null);
            Assert.That(c.TryAnswer(true), Is.False);
            Assert.That(c.Wait(), Is.Null);
        }

        [Test]
        public void SinRespuesta_VenceConElRelojReal()
        {
            var c = new ReadOnlyConfirmation(TimeSpan.FromMilliseconds(50));
            Assert.That(c.Wait(), Is.Null);
        }

        [Test]
        public void SegundaPeticion_NoAbreOtra_HastaQueSeLibera()
        {
            var slot = new ReadOnlyConfirmationSlot();
            var first = New();
            var second = New();
            Assert.That(slot.TryOpen(first), Is.True);
            Assert.That(slot.TryOpen(second), Is.False);
            slot.Release(second);   // liberar la que no entró no suelta la pendiente
            Assert.That(slot.TryOpen(second), Is.False);
            slot.Release(first);
            Assert.That(slot.TryOpen(second), Is.True);
        }
    }
}
