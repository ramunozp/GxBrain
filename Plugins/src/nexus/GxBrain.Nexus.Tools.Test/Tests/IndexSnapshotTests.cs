using System.Collections.Generic;
using GxBrain.Nexus.Tools.Tools.Transaction;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class IndexSnapshotTests
    {
        [Test]
        public void TryFrom_ColumnasAscendentes_SeRecrea()
        {
            var ok = IndexSnapshot.TryFrom("IX_CLI", true,
                new List<(string, bool)> { ("CliId", false), ("CliFecha", false) }, out var snap);
            Assert.That(ok, Is.True);
            Assert.That(snap.Name, Is.EqualTo("IX_CLI"));
            Assert.That(snap.IsUnique, Is.True);
            Assert.That(snap.Columns, Is.EqualTo(new[] { "CliId", "CliFecha" }));
        }

        [Test]
        public void TryFrom_MiembroDescendente_NoSeRecrea()
        {
            var ok = IndexSnapshot.TryFrom("IX_X", false,
                new List<(string, bool)> { ("A", false), ("B", true) }, out var snap);
            Assert.That(ok, Is.False);
            Assert.That(snap, Is.Null);
        }

        [Test]
        public void TryFrom_MiembroSinAtributo_NoSeRecrea()
        {
            var ok = IndexSnapshot.TryFrom("IX_X", false, new List<(string, bool)> { (null, false) }, out _);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void TryFrom_SinMiembros_NoSeRecrea()
        {
            var ok = IndexSnapshot.TryFrom("IX_X", false, new List<(string, bool)>(), out _);
            Assert.That(ok, Is.False);
        }

        [Test]
        public void TryFrom_SinNombre_NoSeRecrea()
        {
            var ok = IndexSnapshot.TryFrom(" ", false, new List<(string, bool)> { ("A", false) }, out _);
            Assert.That(ok, Is.False);
        }
    }
}
