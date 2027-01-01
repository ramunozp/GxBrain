using GxBrain.Nexus.Tools.Tools.Ide;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class DeletedEditorPolicyTests
    {
        [TestCase(false, false, false, false, true)]   // ya no existe en la KB
        [TestCase(false, false, true, true, true)]     // marcado como borrado (caché desactualizada)
        [TestCase(false, false, false, true, false)]   // existe
        [TestCase(true, false, false, false, false)]   // nuevo sin guardar
        [TestCase(false, true, false, false, false)]   // en memoria
        public void IsStale_decide_segun_el_estado(bool isNew, bool inMemory, bool deleted, bool exists, bool expected)
        {
            Assert.That(DeletedEditorPolicy.IsStale(isNew, inMemory, deleted, exists), Is.EqualTo(expected));
        }
    }
}
