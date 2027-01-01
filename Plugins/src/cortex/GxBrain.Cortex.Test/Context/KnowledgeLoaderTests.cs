using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class KnowledgeLoaderTests
    {
        private string _knowledgeDir;

        [SetUp]
        public void SetUp()
        {
            _knowledgeDir = Path.Combine(Path.GetTempPath(), "gxbrain-knowledge-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_knowledgeDir);
            Directory.CreateDirectory(Path.Combine(_knowledgeDir, "rag"));
            Directory.CreateDirectory(Path.Combine(_knowledgeDir, "skill"));
            Directory.CreateDirectory(Path.Combine(_knowledgeDir, "structure"));
            Directory.CreateDirectory(Path.Combine(_knowledgeDir, "standards"));
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_knowledgeDir)) Directory.Delete(_knowledgeDir, true); } catch { }
        }

        private void CreateFile(string folder, string name, string content)
        {
            var path = Path.Combine(_knowledgeDir, folder, name);
            File.WriteAllText(path, content, System.Text.Encoding.UTF8);
        }

        [Test]
        public void Constructor_WithValidPath_LoadsUniversalFiles()
        {
            CreateFile("rag", "genexus-variable-rag.md", "# Variable RAG content");
            CreateFile("rag", "genexus-best-practices-rag.md", "# Best Practices RAG content");
            CreateFile("skill", "genexus-variable.md", "# Variable skill content");
            CreateFile("skill", "genexus-best-practices.md", "# Best Practices skill content");

            var loader = new KnowledgeLoader(_knowledgeDir);

            Assert.That(loader.HasKnowledge, Is.True);
            Assert.That(loader.GetUniversalRag(), Does.Contain("Variable RAG"));
            Assert.That(loader.GetUniversalRag(), Does.Contain("Best Practices RAG"));
            Assert.That(loader.GetUniversalSkills(), Does.Contain("Variable skill"));
            Assert.That(loader.GetUniversalSkills(), Does.Contain("Best Practices skill"));
        }

        [Test]
        public void Constructor_WithInvalidPath_HasKnowledgeFalse()
        {
            var loader = new KnowledgeLoader("C:\\no\\existe\\path");
            Assert.That(loader.HasKnowledge, Is.False);
            Assert.That(loader.GetUniversalRag(), Is.Null);
#if GX16
            // GX16: el aviso de versión se entrega siempre, aunque no haya conocimiento cargado.
            Assert.That(loader.GetUniversalSkills(), Is.EqualTo(GxVersionKnowledge.Gx16Notice));
#else
            Assert.That(loader.GetUniversalSkills(), Is.Null);
#endif
        }

        [Test]
        public void GetTypeRag_WithValidType_ReturnsContent()
        {
            CreateFile("rag", "genexus-transaction-rag.md", "# Transaction RAG");
            CreateFile("rag", "genexus-procedure-rag.md", "# Procedure RAG");

            var loader = new KnowledgeLoader(_knowledgeDir);

            Assert.That(loader.GetTypeRag("Transaction"), Does.Contain("Transaction RAG"));
            Assert.That(loader.GetTypeRag("Procedure"), Does.Contain("Procedure RAG"));
        }

        [Test]
        public void GetTypeSkill_WithValidType_ReturnsContent()
        {
            CreateFile("skill", "genexus-transaction.md", "# Transaction skill");
            CreateFile("skill", "genexus-procedure.md", "# Procedure skill");

            var loader = new KnowledgeLoader(_knowledgeDir);

            Assert.That(loader.GetTypeSkill("Transaction"), Does.Contain("Transaction skill"));
            Assert.That(loader.GetTypeSkill("Procedure"), Does.Contain("Procedure skill"));
        }

        [Test]
        public void GetAvailableTypes_ReturnsAllSupportedTypes()
        {
            var loader = new KnowledgeLoader(_knowledgeDir);
            var types = loader.GetAvailableTypes();

            Assert.That(types, Does.Contain("Transaction"));
            Assert.That(types, Does.Contain("Procedure"));
            Assert.That(types, Does.Contain("WebPanel"));
            Assert.That(types, Does.Contain("SDT"));
            Assert.That(types, Does.Contain("BC"));
        }

        [Test]
        public void GetTypeRag_WithInvalidType_ReturnsNull()
        {
            var loader = new KnowledgeLoader(_knowledgeDir);
            Assert.That(loader.GetTypeRag("NonExistent"), Is.Null);
            Assert.That(loader.GetTypeRag(""), Is.Null);
            Assert.That(loader.GetTypeRag(null), Is.Null);
        }

        // ── Conocimiento custom del usuario ({environment}/web/GxBrain/rag|skill) ──────────

        private string _customDir;

        [Test]
        public void CustomKnowledge_TypePrefix_SumaAlRagYSkillBaseDelTipo()
        {
            CreateFile("rag", "genexus-procedure-rag.md", "# Procedure RAG base");
            CreateFile("skill", "genexus-procedure.md", "# Procedure skill base");

            _customDir = Path.Combine(Path.GetTempPath(), "gxbrain-custom-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_customDir, "rag"));
            Directory.CreateDirectory(Path.Combine(_customDir, "skill"));
            File.WriteAllText(Path.Combine(_customDir, "rag", "procedure_seguridad.md"), "# Custom RAG seguridad", Encoding.UTF8);
            File.WriteAllText(Path.Combine(_customDir, "skill", "procedure_reglas.md"), "# Custom skill reglas", Encoding.UTF8);

            try
            {
                var loader = new KnowledgeLoader(_knowledgeDir, _customDir);

                var rag = loader.GetTypeRag("Procedure");
                Assert.That(rag, Does.Contain("Procedure RAG base"), "el base sigue estando");
                Assert.That(rag, Does.Contain("Custom RAG seguridad"), "se suma el custom");

                var skill = loader.GetTypeSkill("Procedure");
                Assert.That(skill, Does.Contain("Procedure skill base"));
                Assert.That(skill, Does.Contain("Custom skill reglas"));
            }
            finally
            {
                try { Directory.Delete(_customDir, true); } catch { }
            }
        }

        [Test]
        public void CustomKnowledge_PrefijoSinTipoConocido_SeSumaComoUniversal()
        {
            CreateFile("rag", "genexus-variable-rag.md", "# Variable RAG base");
            CreateFile("rag", "genexus-best-practices-rag.md", "# Best Practices RAG base");
            CreateFile("skill", "genexus-variable.md", "# Variable skill base");
            CreateFile("skill", "genexus-best-practices.md", "# Best Practices skill base");

            _customDir = Path.Combine(Path.GetTempPath(), "gxbrain-custom-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_customDir, "rag"));
            File.WriteAllText(Path.Combine(_customDir, "rag", "seguridad_general.md"), "# Regla universal de seguridad", Encoding.UTF8);

            try
            {
                var loader = new KnowledgeLoader(_knowledgeDir, _customDir);
                Assert.That(loader.GetUniversalRag(), Does.Contain("Regla universal de seguridad"));
            }
            finally
            {
                try { Directory.Delete(_customDir, true); } catch { }
            }
        }

        [Test]
        public void CustomKnowledge_CarpetaInexistente_NoRompe()
        {
            CreateFile("rag", "genexus-procedure-rag.md", "# Procedure RAG base");
            var loader = new KnowledgeLoader(_knowledgeDir, Path.Combine(Path.GetTempPath(), "no-existe-" + Guid.NewGuid().ToString("N")));
            Assert.That(loader.GetTypeRag("Procedure"), Does.Contain("Procedure RAG base"));
        }

        [Test]
        public void EnsureCustomKnowledgeScaffold_CreaCarpetasYReadmeConListaDeTipos()
        {
            _customDir = Path.Combine(Path.GetTempPath(), "gxbrain-scaffold-" + Guid.NewGuid().ToString("N"));
            try
            {
                KnowledgeLoader.EnsureCustomKnowledgeScaffold(_customDir);

                var ragReadme = Path.Combine(_customDir, "rag", "README.md");
                var skillReadme = Path.Combine(_customDir, "skill", "README.md");
                Assert.That(Directory.Exists(Path.Combine(_customDir, "rag")), Is.True);
                Assert.That(Directory.Exists(Path.Combine(_customDir, "skill")), Is.True);
                Assert.That(File.Exists(ragReadme), Is.True);
                Assert.That(File.Exists(skillReadme), Is.True);

                var ragContent = File.ReadAllText(ragReadme);
                Assert.That(ragContent, Does.Contain("Procedure"));
                Assert.That(ragContent, Does.Contain("Transaction"));
                Assert.That(ragContent, Does.Contain("<tipo>_<contexto>.md"));
            }
            finally
            {
                try { Directory.Delete(_customDir, true); } catch { }
            }
        }
    }
}
