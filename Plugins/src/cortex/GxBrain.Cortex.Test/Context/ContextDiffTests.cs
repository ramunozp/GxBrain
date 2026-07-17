using System.Linq;
using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class ContextDiffTests
    {
        [Test]
        public void Compare_DetectsAdded_Removed_AndModified()
        {
            var oldSnapshot = new[]
            {
                new KbContextEntry("Customer", null, "Transaction", "sig-1"),
                new KbContextEntry("OldProc",  null, "Procedure",   "sig-x")
            };
            var newSnapshot = new[]
            {
                new KbContextEntry("Customer", null, "Transaction", "sig-2"), // cambió la firma -> modificado
                new KbContextEntry("NewWeb",   null, "WebPanel",    "sig-n")  // no estaba -> agregado
                // OldProc ya no está -> eliminado
            };

            var w = TestContext.Progress; // escribe directo a la consola
            w.WriteLine("===== ContextDiff =====");
            w.WriteLine("CONTEXTO VIEJO (archivo guardado):");
            foreach (var e in oldSnapshot) w.WriteLine($"   - {e.Name} ({e.Type}) sig={e.Signature}");
            w.WriteLine("CONTEXTO NUEVO (recién generado):");
            foreach (var e in newSnapshot) w.WriteLine($"   - {e.Name} ({e.Type}) sig={e.Signature}");

            var diff = ContextDiff.Compare(oldSnapshot, newSnapshot);

            w.WriteLine("RESULTADO del diff:");
            w.WriteLine("   Agregados   : " + string.Join(", ", diff.Added.Select(e => e.Name)));
            w.WriteLine("   Eliminados  : " + string.Join(", ", diff.Removed.Select(e => e.Name)));
            w.WriteLine("   Modificados : " + string.Join(", ", diff.Modified.Select(e => e.Name)));
            w.WriteLine("   HasChanges  : " + diff.HasChanges);
            w.WriteLine("=======================");

            Assert.That(diff.Added.Select(e => e.Name),    Is.EquivalentTo(new[] { "NewWeb" }),   "agregados");
            Assert.That(diff.Removed.Select(e => e.Name),  Is.EquivalentTo(new[] { "OldProc" }),  "eliminados");
            Assert.That(diff.Modified.Select(e => e.Name), Is.EquivalentTo(new[] { "Customer" }), "modificados");
            Assert.That(diff.HasChanges, Is.True, "debe reportar cambios");
        }
    }
}
