using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GxBrain.Cortex.Context;
using NUnit.Framework;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class PatternContextTests
    {
        private string _dir;

        [SetUp]
        public void SetUp() => _dir = Path.Combine(Path.GetTempPath(), "gxbrain-cortex-pat-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown() { try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { } }

        private sealed class FakeKbReader : IKbReader
        {
            private readonly IReadOnlyList<KbObjectInfo> _objs;
            public FakeKbReader(IReadOnlyList<KbObjectInfo> objs) => _objs = objs;
            public IReadOnlyList<KbObjectInfo> ReadAll() => _objs;
        }

        private sealed class FakePatternReader : IPatternInfoReader
        {
            private readonly Func<string, PatternInfo> _f;
            public int Calls;
            public FakePatternReader(Func<string, PatternInfo> f) => _f = f;
            public PatternInfo Read(string name, string type) { Calls++; return _f(name); }
        }

        private ContextService Svc(IPatternInfoReader pr)
        {
            var svc = new ContextService(new FakeKbReader(new[]
            {
                new KbObjectInfo("WWP_ParameterWW", "WebPanel", "WWP"),
                new KbObjectInfo("WWP_Parameter", "Transaction", "WWP"),
                new KbObjectInfo("Plano", "Transaction", "WWP")
            }), new ContextStore(_dir), patternReader: pr);
            svc.Build();
            return svc;
        }

        [Test]
        public void ObjetoGenerado_AgregaBloqueConAdvertencia()
        {
            var pr = new FakePatternReader(n => new PatternInfo(true, "WorkWithPlus", "WorkWithPlusWWP_Parameter",
                "WWP_Parameter", "Transaction", "Selection", "settings"));
            var ctx = Svc(pr).BuildPromptContext("revisa WWP_ParameterWW", "", null, null);
            Assert.That(ctx.Sections.Any(s => s.Name == "patternContext" && s.Present), Is.True);
            Assert.That(ctx.Markdown, Does.Contain("GENERADO por el patrón WorkWithPlus"));
            Assert.That(ctx.Markdown, Does.Contain("se pierden al re-aplicar el patrón"));
            Assert.That(ctx.Markdown, Does.Contain("get_pattern_instance objectName=WWP_Parameter"));
            Assert.That(ctx.Markdown, Does.Contain("Selection"));
        }

        [Test]
        public void ObjetoPadre_AgregaIndiceSinArbol()
        {
            var pr = new FakePatternReader(n => new PatternInfo(false, "WorkWithPlus", "WorkWithPlusWWP_Parameter",
                "WWP_Parameter", "Transaction", generatedObjects: new[]
                {
                    new PatternGeneratedItem("WWP_ParameterWW", "WebPanel", "Selection"),
                    new PatternGeneratedItem("WWP_ParameterView", "WebPanel", "View")
                }));
            var ctx = Svc(pr).BuildPromptContext("revisa WWP_Parameter", "", null, null);
            Assert.That(ctx.Markdown, Does.Contain("PADRE de una instancia"));
            Assert.That(ctx.Markdown, Does.Contain("WWP_ParameterWW (WebPanel) rol: Selection"));
            Assert.That(ctx.Markdown, Does.Contain("WWP_ParameterView (WebPanel) rol: View"));
        }

        [Test]
        public void SinPatron_NoAgregaBloque()
        {
            var pr = new FakePatternReader(n => null);
            var ctx = Svc(pr).BuildPromptContext("revisa Plano", "", null, null);
            Assert.That(pr.Calls, Is.EqualTo(1));
            Assert.That(ctx.Sections.Any(s => s.Name == "patternContext" && s.Present), Is.False);
            Assert.That(ctx.Markdown, Does.Not.Contain("Patrón del objeto"));
        }

        [Test]
        public void LectorLanza_NoRompeElContexto()
        {
            var pr = new FakePatternReader(n => throw new InvalidOperationException("SDK caído"));
            var ctx = Svc(pr).BuildPromptContext("revisa Plano", "", null, null);
            Assert.That(ctx.DetectedObject, Is.EqualTo("Plano"));
            Assert.That(ctx.Sections.Any(s => s.Name == "patternContext" && s.Present), Is.False);
        }

        [Test]
        public void SinObjetoDetectado_NoConsultaElLector()
        {
            var pr = new FakePatternReader(n => null);
            Svc(pr).BuildPromptContext("hola", "", null, null);
            Assert.That(pr.Calls, Is.EqualTo(0));
        }

        [Test]
        public void IndiceGrande_RespetaTopeDe8KB()
        {
            var items = Enumerable.Range(0, 2000)
                .Select(i => new PatternGeneratedItem("ObjetoGenerado" + i, "Procedure", "Export")).ToList();
            var info = new PatternInfo(false, "WorkWithPlus", "WWPInst", "Padre", "Transaction", generatedObjects: items);
            var block = PatternContextFormatter.Format("Padre", info);
            Assert.That(block.Length, Is.LessThanOrEqualTo(PatternContextFormatter.MaxChars));
            Assert.That(block, Does.Contain("y "));
            Assert.That(block, Does.Contain("get_generated_objects_for_instance"));
        }
    }
}
