using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class ContextStoreTests
    {
        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "gxbrain-cortex-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { /* best effort */ }
        }

        [Test]
        public void SaveThenLoad_RoundtripsTheSnapshot()
        {
            var store = new ContextStore(_dir);
            var entries = new[]
            {
                new KbContextEntry("A", null, "Transaction", "sig-a"),
                new KbContextEntry("B", null, "Procedure",   "sig-b")
            };

            store.SaveSnapshot(entries);
            var loaded = store.LoadSnapshot();

            Assert.That(store.HasSnapshot(), Is.True);
            Assert.That(loaded.Select(e => e.Name),      Is.EquivalentTo(new[] { "A", "B" }));
            Assert.That(loaded.Single(e => e.Name == "A").Signature, Is.EqualTo("sig-a"));
        }

        [Test]
        public void LoadSnapshot_ReturnsEmpty_WhenNoFile()
        {
            var store = new ContextStore(_dir);
            Assert.That(store.HasSnapshot(), Is.False);
            Assert.That(store.LoadSnapshot(), Is.Empty);
        }
    }
}
