using System.Collections.Generic;
using GxBrain.Nexus.Tools.Tools.Base;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class UndoSurplusTests
    {
        [Test]
        public void Added_DiferenciaSinNegativos()
        {
            Assert.AreEqual(1, UndoSurplus.Added(2, 3));
            Assert.AreEqual(0, UndoSurplus.Added(3, 2));
            Assert.AreEqual(0, UndoSurplus.Added(0, 0));
        }

        [Test]
        public void Newest_DevuelveLosUltimosEnOrden()
        {
            var items = new List<string> { "a", "b", "c" };
            CollectionAssert.AreEqual(new[] { "b", "c" }, UndoSurplus.Newest(items, 2));
        }

        [Test]
        public void Newest_SinSobrantesOSobrantesMayoresQueLaLista()
        {
            var items = new List<string> { "a", "b" };
            CollectionAssert.IsEmpty(UndoSurplus.Newest(items, 0));
            CollectionAssert.IsEmpty(UndoSurplus.Newest(items, -1));
            CollectionAssert.AreEqual(new[] { "a", "b" }, UndoSurplus.Newest(items, 5));
            CollectionAssert.IsEmpty(UndoSurplus.Newest<string>(null, 1));
        }
    }
}
