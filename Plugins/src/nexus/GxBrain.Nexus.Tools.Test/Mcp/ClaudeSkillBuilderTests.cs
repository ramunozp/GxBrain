using System.IO;
using GxBrain.Nexus.Plugin.Mcp;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>Skill de GxBrain: mismo texto para todos los agentes, en web\.agents\skills y web\.claude\skills.</summary>
    [TestFixture]
    public class ClaudeSkillBuilderTests
    {
        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "claude-skill-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_dir, "skill"));
            Directory.CreateDirectory(Path.Combine(_dir, "rag"));
            foreach (var f in new[] { "genexus-procedure.md", "genexus-dso.md", "genexus-gxtools.md", "README.md" })
                File.WriteAllText(Path.Combine(_dir, "skill", f), "x");
            File.WriteAllText(Path.Combine(_dir, "rag", "genexus-transaction-rag.md"), "x");
        }

        [TearDown]
        public void TearDown()
        {
            try { Directory.Delete(_dir, true); }
            catch (IOException ex) { TestContext.Progress.WriteLine("No se pudo borrar " + _dir + ": " + ex.Message); }
        }

        [Test]
        public void Build_IncluyeLaLineaDePlataformaSiSeDa()
        {
            var linea = GxBrain.Core.Models.PanelTypeResolver.Describe(
                new GxBrain.Core.Models.PlatformProfile(GxBrain.Core.Models.PlatformKind.SmartDevices));
            var skill = KbSkillBuilder.Build("0.1.0.1", false, _dir, new string[0], new string[0], null, linea);
            Assert.That(skill, Does.Contain("Plataforma de la KB: Smart Devices (principal)"));

            var sin = KbSkillBuilder.Build("0.1.0.1", false, _dir, new string[0], new string[0], null);
            Assert.That(sin, Does.Not.Contain("Plataforma de la KB"));
        }

        [Test]
        public void Build_TieneEncabezadoDeSkillYReferenciaAlArchivoDelPuerto()
        {
            var skill = KbSkillBuilder.Build("0.1.0.1", false, _dir, new[] { "genexus-procedure.md" },
                new[] { "genexus-transaction-rag.md" }, "<!-- skill -->\n# GxTools\ncuerpo");

            Assert.That(skill, Does.StartWith("---\nname: gxbrain\ndescription: \""));
            Assert.That(skill, Does.Contain("GxBrain/mcp_port.txt"));
            Assert.That(skill, Does.Contain("`.mcp.json`"), "la conexión es automática por .mcp.json");
            Assert.That(skill, Does.Not.Contain("claude mcp add"), "un registro manual taparía el puerto de .mcp.json");
            Assert.That(skill, Does.Contain("`.codex/config.toml`"));
            Assert.That(skill, Does.Contain("`opencode.json`"));
            Assert.That(skill, Does.Contain("gxbrain.cmd conectar"));
            Assert.That(skill, Does.Contain("validate_plan"));
            Assert.That(skill, Does.Contain(@"`.\gxbrain.cmd config set <opción> <valor>`"));
            Assert.That(skill, Does.Not.Contain("- `gxbrain config"), "en PowerShell no se reconoce");
            Assert.That(skill, Does.Contain("pregúntale qué quiere cambiar"));
            foreach (var ajena in new[] { "`chatModel`", "`agentModel`", "`language`" })
                Assert.That(skill, Does.Not.Contain(ajena), "no va en la terminal");
            Assert.That(skill, Does.Contain("`genexus-procedure.md`"));
            Assert.That(skill, Does.Contain("`genexus-transaction-rag.md`"));
            Assert.That(skill, Does.Contain("# GxTools\ncuerpo"));
            Assert.That(skill, Does.Not.Contain("<!-- skill -->"), "el marcador del catálogo no va al skill");
            Assert.That(skill, Does.Not.Contain("\r\n"));
        }

        [Test]
        public void Build_ReglaDeFuentesQuedaDentroDelFlujoObligatorio()
        {
            var skill = KbSkillBuilder.Build("0.1.0.1", false, _dir, new[] { "genexus-procedure.md" },
                new[] { "genexus-rules-rag.md" }, null);

            int inicioFlujo = skill.IndexOf("## 2. Flujo obligatorio", System.StringComparison.Ordinal);
            int finFlujo = skill.IndexOf("## Configuración de GxBrain desde la terminal", System.StringComparison.Ordinal);
            int regla = skill.IndexOf("Dudas de GeneXus", System.StringComparison.Ordinal);

            Assert.That(inicioFlujo, Is.GreaterThanOrEqualTo(0));
            Assert.That(finFlujo, Is.GreaterThan(inicioFlujo));
            Assert.That(regla, Is.GreaterThan(inicioFlujo), "la regla de fuentes va dentro de «## 2. Flujo obligatorio»");
            Assert.That(regla, Is.LessThan(finFlujo), "la regla de fuentes va dentro de «## 2. Flujo obligatorio»");
            Assert.That(skill.Substring(regla, finFlujo - regla), Does.Contain("web"));
        }

        [Test]
        public void Build_IndicePorTemaNombraSoloArchivosPresentes()
        {
            var skill = KbSkillBuilder.Build("0.1.0.1", false, _dir, new[] { "genexus-procedure.md" },
                new[] { "genexus-rules-rag.md", "genexus-triggers-rag.md" }, null);

            Assert.That(skill, Does.Contain("Cuándo se dispara una regla, Default, valor anterior → `genexus-rules-rag.md`, `genexus-triggers-rag.md`"));
            Assert.That(skill, Does.Not.Contain("genexus-bc-rag.md"), "un archivo que no está en la lista no se nombra");
            Assert.That(skill, Does.Not.Contain("Commit y transaccionalidad"), "un tema sin archivos presentes no aparece");
        }

        [Test]
        public void Build_Gx16_AgregaAvisoDeVersion()
        {
            var skill = KbSkillBuilder.Build("0.1.0.1", true, _dir, new string[0], new string[0], "x");

            Assert.That(skill, Does.Contain("KB GeneXus 16"));
            Assert.That(skill, Does.Contain(GxBrain.Cortex.Context.GxVersionKnowledge.Gx16Notice));
        }

        [Test]
        public void Build_SinGuiaDeTools_IndicaUsarGetContext()
        {
            var skill = KbSkillBuilder.Build("0.1.0.1", false, _dir, new string[0], new string[0], null);

            Assert.That(skill, Does.Contain("No se encontró `genexus-gxtools.md`"));
        }

        [Test]
        public void ListKnowledgeFiles_ExcluyeReadmeGxtoolsYDocsDeOtraVersion()
        {
            var gx18 = KbSkillBuilder.ListKnowledgeFiles(Path.Combine(_dir, "skill"), gx16: false);
            var gx16 = KbSkillBuilder.ListKnowledgeFiles(Path.Combine(_dir, "skill"), gx16: true);

            Assert.That(gx18, Is.EquivalentTo(new[] { "genexus-dso.md", "genexus-procedure.md" }));
            Assert.That(gx16, Is.EquivalentTo(new[] { "genexus-procedure.md" }));
        }

        [Test]
        public void TargetPaths_AgentsYClaudeDeLaCarpetaWeb()
        {
            var web = Path.Combine("kb", "web");
            Assert.That(KbSkillBuilder.TargetPaths(web), Is.EqualTo(new[]
            {
                Path.Combine(web, ".agents", "skills", "gxbrain", "SKILL.md"),
                Path.Combine(web, ".claude", "skills", "gxbrain", "SKILL.md")
            }));
        }

        // Las pruebas corren desde una copia: la guía se busca desde el archivo fuente.
        private static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = null) => path;

        [TestCase(false)]
        [TestCase(true)]
        public void Build_ConLaGuiaReal_NoNombraClientesFueraDeLaLista(bool gx16)
        {
            var dir = Path.GetDirectoryName(SourceFile());
            while (dir != null && !File.Exists(Path.Combine(dir, "knowledge", "skill", "genexus-gxtools.md")))
                dir = Path.GetDirectoryName(dir);
            Assert.That(dir, Is.Not.Null, "no se encontró knowledge/skill");
            var body = File.ReadAllText(Path.Combine(dir, "knowledge", "skill", "genexus-gxtools.md"));

            var skill = KbSkillBuilder.Build("0.1.0.1", gx16, _dir, new string[0], new string[0], body);

            int a = skill.IndexOf(KbSkillBuilder.ClientsStart, System.StringComparison.Ordinal);
            int b = skill.IndexOf(KbSkillBuilder.ClientsEnd, System.StringComparison.Ordinal);
            Assert.That(a, Is.GreaterThan(0));
            Assert.That(b, Is.GreaterThan(a));
            var resto = skill.Remove(a, b - a);
            Assert.That(resto.ToLowerInvariant(), Does.Not.Contain("claude").And.Not.Contain("opencode").And.Not.Contain("codex"));
        }

        [Test]
        public void Intro_ConservaLoDelUsuarioEnAgentsMd()
        {
            var contenido = KbAgentIntro.Compose("FORMATO");
            var md = GxBrain.Core.Formatting.ManagedBlock.Upsert("# Mío\nregla propia\n", contenido);

            Assert.That(md, Does.Contain("regla propia"));
            Assert.That(md, Does.Contain("`get_context`").And.Contain("`apply_plan`").And.Contain(".agents/skills/gxbrain/SKILL.md"));
            Assert.That(md.IndexOf("get_context", System.StringComparison.Ordinal), Is.LessThan(md.IndexOf("FORMATO", System.StringComparison.Ordinal)));
            Assert.That(GxBrain.Core.Formatting.ManagedBlock.Upsert(md, contenido), Is.EqualTo(md));
        }
    }
}
