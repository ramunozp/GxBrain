using System.Linq;
using GxBrain.Nexus.Tools.Tools.Base;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    // Aviso de listado cortado: sin SDK ni IDE.
    [TestFixture]
    public class ListCutTests
    {
        [TestCase(3, 3, false)]
        [TestCase(5, 5, false)]
        [TestCase(8, 5, true)]
        public void Describe_TotalYAviso(int available, int shown, bool truncated)
        {
            var items = ListCut.Take(Enumerable.Range(1, available), 5, out int total);
            var r = ListCut.Describe(new { count = items.Count, objects = items }, items.Count, total, "maxResults");

            Assert.That((int)r["count"], Is.EqualTo(shown));
            Assert.That((int)r["total"], Is.EqualTo(available));
            Assert.That((bool)r["truncated"], Is.EqualTo(truncated));
            Assert.That((string)r["message"], Is.EqualTo(truncated
                ? "Se muestran 5 de 8; pide maxResults mayor para verlos todos" : null));
            Assert.That(r.ContainsKey("message"), Is.EqualTo(truncated));
        }

        [TestCase(3, 3, false)]
        [TestCase(5, 5, false)]
        [TestCase(8, 5, true)]
        public void TakeProbing_SinTotal(int available, int shown, bool truncated)
        {
            var items = ListCut.TakeProbing(n => Enumerable.Range(1, available).Take(n), 5, out bool cut);
            var r = ListCut.DescribeUnknownTotal(new { count = items.Count }, cut, ListCut.MoreMessage(items.Count, "count"));

            Assert.That(items.Count, Is.EqualTo(shown));
            Assert.That(cut, Is.EqualTo(truncated));
            Assert.That(r.ContainsKey("total"), Is.False);
            Assert.That(r.ContainsKey("message"), Is.EqualTo(truncated));
        }
    }
}
