using System;
using System.Linq;
using System.Text;
using GxBrain.Core.Formatting;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Marco del plan en la terminal; el texto del chat no cambia.</summary>
    [TestFixture]
    public class TerminalPlanBlockTests
    {
        private const string Code = "    Event 'X'\n\n        msg('a')\n    EndEvent";

        private static string Body(bool fenced, string code = Code)
        {
            var sb = new StringBuilder();
            sb.AppendLine("- Escribir Events");
            GxBrainBlocks.AppendCode(sb, code, fenced);
            sb.Append("planId: 1");
            return sb.ToString();
        }

        private static string[] Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

        [Test]
        public void Terminal_TodoDentroDeUnaCerca_ConRielEnCadaLinea_YLaSangria()
        {
            var lines = Lines(GxBrainBlocks.AnswerForTerminal("PLAN", Body(false)));

            Assert.That(lines.First(), Is.EqualTo("```"));
            Assert.That(lines.Last(), Is.EqualTo("```"));
            Assert.That(lines[1], Is.EqualTo("┏━ PLAN"));
            Assert.That(lines[lines.Length - 2], Is.EqualTo("┗━━"));
            var inner = lines.Skip(2).Take(lines.Length - 4).ToList();
            Assert.That(inner.All(l => l.StartsWith(GxBrainBlocks.AnswerRail)), Is.True, string.Join("\n", inner));
            Assert.That(inner, Does.Contain("┃      Event 'X'"));
            Assert.That(inner, Does.Contain("┃          msg('a')"));
            Assert.That(string.Join("\n", lines), Does.Not.Contain("genexus"));
        }

        [Test]
        public void Terminal_ContenidoConCercas_UsaUnaMasLarga()
        {
            var lines = Lines(GxBrainBlocks.AnswerForTerminal("PLAN", Body(false, "a\n````\nb")));
            Assert.That(lines.First(), Is.EqualTo("`````"));
            Assert.That(lines.Last(), Is.EqualTo("`````"));
        }

        [Test]
        public void Chat_SigueIgual()
        {
            var text = string.Join("\n", Lines(GxBrainBlocks.Answer("PLAN", Body(true, "  Event 'X'\nEndEvent  "))));
            Assert.That(text, Is.EqualTo("┏━ PLAN\n┃  - Escribir Events\n```genexus\nEvent 'X'\nEndEvent\n```\n┃  planId: 1\n┗━━"));
        }

        [Test]
        public void Guia_ParaHacerAMano_QuedaSinLenguajeNiRiel()
        {
            var guide = GxBrainBlocks.PlainCodeFences("Pega:\n```genexus\n  &a = 1\n```\n```json\r\n{}\r\n```\n");
            Assert.That(guide, Is.EqualTo("Pega:\n```\n  &a = 1\n```\n```\r\n{}\r\n```\n"));
        }
    }
}
