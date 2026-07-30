using System.Collections.Generic;
using NUnit.Framework;
using GxBrain.Nexus.Plugin.Mcp.Chunking;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Motor de Costura (CURRENT_TASK_SPEC.md §3.3) — el caso que el planteo original NO resolvía:
    /// dos ediciones en la misma corrida donde la primera cambia el tamaño del archivo y desplaza
    /// las líneas de la segunda.
    /// </summary>
    [TestFixture]
    public class BlockAssemblerTests
    {
        [Test]
        public void Apply_SingleReplace_KeepsRestOfFileIntact()
        {
            var original = "L1\nL2\nL3\nL4\nL5";
            var edits = new List<BlockEdit> { new BlockEdit(2, 3, "NUEVA-2\nNUEVA-3") };

            var result = BlockAssembler.Apply(original, edits);

            Assert.That(result, Is.EqualTo("L1\nNUEVA-2\nNUEVA-3\nL4\nL5"));
        }

        [Test]
        public void Apply_TwoEditsSameRun_SecondOffsetShiftsWhenFirstGrows()
        {
            // El primer bloque (L2-L3, 2 líneas) se reemplaza por 4 líneas nuevas — el segundo
            // target (L5-L5 en la numeración ORIGINAL) debe seguir apuntando a "L5" (valor "OLD-5"),
            // no a lo que esa posición pasó a ser tras la primera costura.
            var original = "L1\nL2\nL3\nL4\nOLD-5\nL6";
            var edits = new List<BlockEdit>
            {
                new BlockEdit(2, 3, "N2\nN3\nN3b\nN3c"), // crece 2 líneas
                new BlockEdit(5, 5, "NUEVA-5"),           // referido a la línea 5 ORIGINAL (OLD-5)
            };

            var result = BlockAssembler.Apply(original, edits);

            Assert.That(result, Is.EqualTo("L1\nN2\nN3\nN3b\nN3c\nL4\nNUEVA-5\nL6"));
        }

        [Test]
        public void Apply_TwoEditsSameRun_SecondOffsetShiftsWhenFirstShrinks()
        {
            var original = "L1\nL2\nL3\nL4\nOLD-5\nL6";
            var edits = new List<BlockEdit>
            {
                new BlockEdit(2, 4, "N2"), // 3 líneas originales -> 1 línea nueva (se achica 2)
                new BlockEdit(5, 5, "NUEVA-5"),
            };

            var result = BlockAssembler.Apply(original, edits);

            Assert.That(result, Is.EqualTo("L1\nN2\nNUEVA-5\nL6"));
        }

        [Test]
        public void Apply_Insertion_DoesNotRemoveAnyOriginalLine()
        {
            var original = "L1\nL2\nL3";
            var edits = new List<BlockEdit> { new BlockEdit(3, 2, "NUEVA-SUB") }; // EndLine < StartLine = inserción antes de L3

            var result = BlockAssembler.Apply(original, edits);

            Assert.That(result, Is.EqualTo("L1\nL2\nNUEVA-SUB\nL3"));
        }

        [Test]
        public void Apply_OutOfRangeEdit_ClampsInsteadOfThrowing()
        {
            var original = "L1\nL2";
            var edits = new List<BlockEdit> { new BlockEdit(1, 999, "REEMPLAZO") };

            Assert.DoesNotThrow(() =>
            {
                var result = BlockAssembler.Apply(original, edits);
                Assert.That(result, Is.EqualTo("REEMPLAZO"));
            });
        }
    }
}
