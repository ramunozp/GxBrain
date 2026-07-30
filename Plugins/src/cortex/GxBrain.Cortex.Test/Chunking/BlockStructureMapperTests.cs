using System.Linq;
using NUnit.Framework;
using GxBrain.Cortex.Chunking;

namespace GxBrain.Cortex.Test.Chunking
{
    [TestFixture]
    public class BlockStructureMapperTests
    {
        [Test]
        public void Map_EmptyContent_ReturnsSingleLooseBlock()
        {
            var idx = BlockStructureMapper.Map(string.Empty, GxPartKind.Source);
            Assert.That(idx.Blocks.Count, Is.EqualTo(1));
            Assert.That(idx.Blocks[0].Kind, Is.EqualTo(CodeBlockKind.Loose));
        }

        [Test]
        public void Map_Source_RecognizesSubAndForEach()
        {
            var content =
                "&x = 1\n" +
                "Sub 'ValidarStock'\n" +
                "    For Each\n" +
                "        Where Stock > 0\n" +
                "    EndFor\n" +
                "EndSub\n" +
                "&y = 2";

            var idx = BlockStructureMapper.Map(content, GxPartKind.Source);

            var sub = idx.Blocks.Single(b => b.Kind == CodeBlockKind.Sub);
            Assert.That(sub.Label, Is.EqualTo("ValidarStock"));
            Assert.That(sub.StartLine, Is.EqualTo(2));
            Assert.That(sub.EndLine, Is.EqualTo(6));

            var forEach = idx.Blocks.Single(b => b.Kind == CodeBlockKind.ForEach);
            Assert.That(forEach.StartLine, Is.EqualTo(3));
            Assert.That(forEach.EndLine, Is.EqualTo(5));
            Assert.That(forEach.ParentIndex, Is.Not.Null);
            Assert.That(idx.Blocks[forEach.ParentIndex.Value].Kind, Is.EqualTo(CodeBlockKind.Sub));

            // Cobertura 100%: todas las líneas (1..7) están cubiertas por algún bloque.
            var loose = idx.Blocks.Where(b => b.Kind == CodeBlockKind.Loose).ToList();
            Assert.That(loose.Any(b => b.StartLine == 1 && b.EndLine == 1), Is.True);
            Assert.That(loose.Any(b => b.StartLine == 7 && b.EndLine == 7), Is.True);
        }

        [Test]
        public void Map_Events_RecognizesNamedAndBuiltinEvents()
        {
            var content =
                "Event 'Enter'\n" +
                "    &a = 1\n" +
                "EndEvent\n" +
                "Event Refresh\n" +
                "    &b = 2\n" +
                "EndEvent\n";

            var idx = BlockStructureMapper.Map(content, GxPartKind.Events);
            var events = idx.Blocks.Where(b => b.Kind == CodeBlockKind.Event).ToList();

            Assert.That(events.Count, Is.EqualTo(2));
            Assert.That(events[0].Label, Is.EqualTo("Enter"));
            Assert.That(events[1].Label, Is.EqualTo("Refresh"));
        }

        [Test]
        public void Map_Rules_SplitsBySemicolonTerminatedStatements()
        {
            var content =
                "PARM(\n" +
                "    IN: &a,\n" +
                "    OUT: &b\n" +
                "    );\n" +
                "\n" +
                "&c = 1; // comentario con ; adentro que no debe cortar antes\n";

            var idx = BlockStructureMapper.Map(content, GxPartKind.Rules);
            var rules = idx.Blocks.Where(b => b.Kind == CodeBlockKind.Rule).ToList();

            Assert.That(rules.Count, Is.EqualTo(2));
            Assert.That(rules[0].StartLine, Is.EqualTo(1));
            Assert.That(rules[0].EndLine, Is.EqualTo(4));
            Assert.That(rules[1].StartLine, Is.EqualTo(6));
            Assert.That(rules[1].EndLine, Is.EqualTo(6));
        }

        [Test]
        public void Map_UnbalancedBlock_ClosesAtEndOfFileInsteadOfThrowing()
        {
            var content = "Sub 'Incompleta'\n&x = 1";
            Assert.DoesNotThrow(() =>
            {
                var idx = BlockStructureMapper.Map(content, GxPartKind.Source);
                var sub = idx.Blocks.Single(b => b.Kind == CodeBlockKind.Sub);
                Assert.That(sub.EndLine, Is.EqualTo(2));
            });
        }

        [Test]
        public void ToCompactListing_NeverIncludesOriginalContent()
        {
            var content = "Sub 'Secreta'\n&clave = \"no-debe-viajar-al-listado\"\nEndSub\n";
            var idx = BlockStructureMapper.Map(content, GxPartKind.Source);
            var listing = idx.ToCompactListing();
            Assert.That(listing, Does.Not.Contain("no-debe-viajar-al-listado"));
            Assert.That(listing, Does.Contain("Sub 'Secreta'"));
        }
    }
}
