using System.Text;
using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class KnowledgeBudgetTests
    {
        private static string Doc(string title, int sections)
        {
            var sb = new StringBuilder("# " + title + "\n");
            for (int i = 0; i < sections; i++)
                sb.Append("## ").Append(title).Append(' ').Append(i).Append("\nrelleno relleno relleno relleno relleno relleno relleno relleno relleno relleno\n");
            return sb.ToString();
        }

        [Test]
        public void Apply_BajoElTope_NoToca()
        {
            var input = new ContextAssemblyInput { Rag = "abc", UniversalRag = "def" };
            KnowledgeBudget.Apply(input, 1000, null);
            Assert.That(input.Rag, Is.EqualTo("abc"));
            Assert.That(input.UniversalRag, Is.EqualTo("def"));
        }

        [Test]
        public void Apply_SobreElTope_RecortaPrimeroUniversalLuegoMencion_YConservaElTipo()
        {
            var input = new ContextAssemblyInput
            {
                Rag = Doc("TIPO", 60),
                TypeSkill = Doc("SKILLTIPO", 10),
                MentionedRag = Doc("MENCION", 100),
                UniversalRag = Doc("UNIVERSAL", 100),
            };
            var rag = input.Rag;
            var skill = input.TypeSkill;
            var total = rag.Length + skill.Length + input.MentionedRag.Length + input.UniversalRag.Length;
            var cap = rag.Length + skill.Length + 6000;

            KnowledgeBudget.Apply(input, cap, null);

            Assert.That(input.Rag, Is.EqualTo(rag), "el tipo no se recorta");
            Assert.That(input.TypeSkill, Is.EqualTo(skill));
            var after = input.Rag.Length + input.TypeSkill.Length + (input.MentionedRag?.Length ?? 0) + (input.UniversalRag?.Length ?? 0);
            Assert.That(after, Is.LessThan(total));
            Assert.That(after, Is.LessThanOrEqualTo(cap + 300), "queda dentro del tope (más el aviso de recorte)");
            Assert.That(input.UniversalRag == null || input.UniversalRag.Length < Doc("UNIVERSAL", 100).Length, Is.True);
        }

        [Test]
        public void Apply_SoloTipoSuperaElTope_RecortaElTipoComoUltimoRecurso()
        {
            var input = new ContextAssemblyInput { Rag = Doc("TIPO", 400) };
            var original = input.Rag.Length;
            KnowledgeBudget.Apply(input, 10000, null);
            Assert.That(input.Rag.Length, Is.LessThan(original));
            Assert.That(input.Rag.Length, Is.LessThanOrEqualTo(10000));
            Assert.That(input.Rag, Does.Contain("contenido recortado"));
        }

        [Test]
        public void TrimToBudget_ConservaSeccionesRelevantesAlPrompt()
        {
            var sb = new StringBuilder("# Doc\n");
            for (int i = 0; i < 200; i++)
                sb.Append("## S").Append(i).Append("\n").Append(i == 150 ? "tema especial paginacion aqui\n" : "relleno relleno relleno relleno relleno relleno relleno relleno\n");
            var res = KnowledgeTrimmer.TrimToBudget(sb.ToString(), 2000, "como hago paginacion");
            Assert.That(res.Length, Is.LessThanOrEqualTo(2000));
            Assert.That(res, Does.Contain("paginacion aqui"));
        }
    }
}
