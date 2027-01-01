using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class KnowledgeLoaderDependsAndMentionTests
    {
        private string _dir;

        [SetUp]
        public void SetUp()
        {
            var baseDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tmp-knowledge");
            _dir = Path.Combine(baseDir, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_dir, "rag"));
            Directory.CreateDirectory(Path.Combine(_dir, "skill"));
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch (Exception) { /* limpieza best-effort de test */ }
        }

        private void Write(string folder, string name, string content) =>
            File.WriteAllText(Path.Combine(_dir, folder, name), content, new UTF8Encoding(false));

        private void WriteCatalog(string entriesJson) =>
            File.WriteAllText(Path.Combine(_dir, "knowledge_catalog.json"),
                "{\"version\":\"1.0\",\"entries\":[" + entriesJson + "]}", new UTF8Encoding(false));

        // ── 1. depends_on con comentario HTML previo al front-matter ─────────────

        [Test]
        public void DependsOn_ConComentarioHtmlPrevio_SeResuelveYNoInyectaFrontMatter()
        {
            Write("rag", "genexus-transaction-rag.md",
                "<!-- creado por RAMP -->\n---\ndepends_on: [genexus-attribute-rag.md, genexus-events-rag.md]\n---\n# Transaction RAG\ncuerpo-trn");
            Write("rag", "genexus-attribute-rag.md", "<!-- creado por RAMP -->\n# Attribute RAG\ncuerpo-attr");
            Write("rag", "genexus-events-rag.md", "<!-- creado por RAMP -->\n---\ndepends_on: [genexus-transaction-rag.md]\n---\n# Events RAG\ncuerpo-events");

            var rag = new KnowledgeLoader(_dir).GetTypeRag("Transaction");

            Assert.That(rag, Does.Contain("cuerpo-trn"));
            Assert.That(rag, Does.Contain("cuerpo-attr"));
            Assert.That(rag, Does.Contain("cuerpo-events"));
            Assert.That(rag, Does.Not.Contain("depends_on"));
            Assert.That(rag, Does.Not.Contain("creado por RAMP"));
            Assert.That(rag, Does.Not.Contain("---"));
        }

        [Test]
        public void DependsOn_CicloYDuplicado_CadaDependenciaEntraUnaSolaVez()
        {
            Write("rag", "genexus-transaction-rag.md", "<!-- x -->\n---\ndepends_on: [genexus-rules-rag.md, genexus-attribute-rag.md]\n---\nTRN-BODY");
            Write("rag", "genexus-rules-rag.md", "<!-- x -->\n---\ndepends_on: [genexus-transaction-rag.md, genexus-attribute-rag.md]\n---\nRULES-BODY");
            Write("rag", "genexus-attribute-rag.md", "ATTR-BODY");

            var rag = new KnowledgeLoader(_dir).GetTypeRag("Transaction");

            Assert.That(CountOf(rag, "TRN-BODY"), Is.EqualTo(1));
            Assert.That(CountOf(rag, "RULES-BODY"), Is.EqualTo(1));
            Assert.That(CountOf(rag, "ATTR-BODY"), Is.EqualTo(1));
        }

        [Test]
        public void DependsOn_DependenciaGigante_SeRecortaConTope()
        {
            var big = new StringBuilder("# Big\n");
            for (int i = 0; i < 400; i++) big.Append("## Seccion ").Append(i).Append("\nlinea de relleno de la seccion con texto suficiente para pesar bastante.\n");
            Write("rag", "genexus-transaction-rag.md", "---\ndepends_on: [genexus-attribute-rag.md]\n---\nTRN-BODY");
            Write("rag", "genexus-attribute-rag.md", big.ToString());

            var rag = new KnowledgeLoader(_dir).GetTypeRag("Transaction");

            Assert.That(rag, Does.Contain("TRN-BODY"));
            Assert.That(rag.Length, Is.LessThan(12000));
            Assert.That(rag, Does.Contain("contenido recortado"));
        }

        // ── 3. alias de tipo ─────────────────────────────────────────────────────

        [Test]
        public void TypeAlias_DesignSystemYAttribute_ResuelvenAlRagCorrecto()
        {
            Write("rag", "genexus-dso-rag.md", "DSO-RAG");
            Write("rag", "genexus-attribute-rag.md", "ATTR-RAG");
            var loader = new KnowledgeLoader(_dir);

#if GX16
            // GX16 no tiene Design System: el RAG de DSO no se entrega.
            Assert.That(loader.GetTypeRag("DesignSystem") ?? string.Empty, Does.Not.Contain("DSO-RAG"));
#else
            Assert.That(loader.GetTypeRag("DesignSystem"), Does.Contain("DSO-RAG"));
#endif
            Assert.That(loader.GetTypeRag("Attribute"), Does.Contain("ATTR-RAG"));
        }

        // ── 4. mención con tope ──────────────────────────────────────────────────

        [Test]
        public void GetMentionedRag_PrimerDocGigante_RespetaTopeYRecortaPorSecciones()
        {
            var big = new StringBuilder("# Query RAG\n");
            for (int i = 0; i < 300; i++)
                big.Append("## Seccion ").Append(i).Append("\n").Append(i == 250 ? "contenido sobre groupby especial\n" : string.Concat(Enumerable.Repeat("relleno ", 30)) + "\n");
            Write("rag", "genexus-query-rag.md", big.ToString());
            WriteCatalog("{\"id\":\"q\",\"folder\":\"rag\",\"file\":\"genexus-query-rag.md\",\"priority\":5,\"keywords\":[\"query\",\"groupby\"]}");

            var res = new KnowledgeLoader(_dir).GetMentionedRag("hazme una query con groupby", null);

            Assert.That(res, Is.Not.Null);
            Assert.That(res.Length, Is.LessThanOrEqualTo(31000));
            Assert.That(res, Does.Contain("groupby especial"), "la sección relevante al prompt se conserva");
            Assert.That(res, Does.Contain("contenido recortado"));
        }

        // ── 2. skills por mención ────────────────────────────────────────────────

        [Test]
        public void GetMentionedSkills_SkillSinTipo_EntraPorKeywordYExcluyeElDelTipoEnFoco()
        {
            Write("skill", "genexus-parm.md", "<!-- skill -->\nPARM-SKILL");
            Write("skill", "genexus-procedure.md", "PROC-SKILL");
            Write("rag", "genexus-parm-rag.md", "PARM-RAG");
            WriteCatalog("{\"id\":\"parm\",\"folder\":\"rag\",\"file\":\"genexus-parm-rag.md\",\"priority\":5,\"keywords\":[\"parm\"]}," +
                         "{\"id\":\"proc\",\"folder\":\"rag\",\"file\":\"genexus-procedure-rag.md\",\"priority\":5,\"keywords\":[\"procedure\"]}");

            var res = new KnowledgeLoader(_dir).GetMentionedSkills("agrega un parm al procedure", "Procedure");

            Assert.That(res, Does.Contain("PARM-SKILL"));
            Assert.That(res, Does.Not.Contain("PROC-SKILL"));
            Assert.That(res, Does.Not.Contain("<!-- skill -->"));
        }

        [Test]
        public void GetMentionedRag_GxTools_PrefiereElSkillBreveSobreElRagGigante()
        {
            Write("rag", "genexus-gxtools-rag.md", "GXTOOLS-RAG-GIGANTE");
            Write("skill", "genexus-gxtools.md", "GXTOOLS-SKILL");
            WriteCatalog("{\"id\":\"g\",\"folder\":\"rag\",\"file\":\"genexus-gxtools-rag.md\",\"priority\":10,\"keywords\":[\"gxtools\"]}");
            var loader = new KnowledgeLoader(_dir);

            Assert.That(loader.GetMentionedRag("cómo uso gxtools", null), Is.Null);
            Assert.That(loader.GetMentionedSkills("cómo uso gxtools", null), Does.Contain("GXTOOLS-SKILL"));
        }

        // ── 6. keyword "&" ───────────────────────────────────────────────────────

        [Test]
        public void Universal_Ampersand_SoloActivaConVariableGeneXus()
        {
            Write("rag", "genexus-variable-rag.md", "VAR-RAG");
            var loader = new KnowledgeLoader(_dir);

            Assert.That(loader.GetUniversalRag("el equipo de R&D revisa algo"), Is.Null);
            Assert.That(loader.GetUniversalRag("asigna &Total = 0"), Does.Contain("VAR-RAG"));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }
    }
}
