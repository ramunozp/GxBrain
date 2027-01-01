using GxBrain.Nexus.Plugin.Mcp;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>Registro local "gxbrain" de Claude Code que tapa al .mcp.json de la carpeta web.</summary>
    [TestFixture]
    public class ClaudeLocalRegistrationTests
    {
        private const string Web = @"C:\Models\Demo\NETModel\web";
        private const int Port = 5572;

        private static string Config(string folder, JObject entry) => new JObject
        {
            ["projects"] = new JObject
            {
                [folder] = new JObject { ["mcpServers"] = new JObject { ["gxbrain"] = entry } }
            }
        }.ToString();

        private static JObject Entry(string url, int? timeout)
        {
            var entry = new JObject { ["type"] = "http", ["url"] = url };
            if (timeout != null) entry["timeout"] = timeout.Value;
            return entry;
        }

        private static bool Shadows(string json) => ClaudeLocalRegistration.ShadowsProjectConfig(json, Web, Port);

        [TestCase(null)]
        [TestCase("")]
        [TestCase("{ esto no es json")]
        [TestCase("[]")]
        [TestCase("{}")]
        [TestCase("{\"projects\":{\"C:/Models/Demo/NETModel/web\":{\"mcpServers\":{}}}}")]
        [TestCase("{\"mcpServers\":{\"gxbrain\":{\"type\":\"http\",\"url\":\"http://localhost:1/\"}}}")] // usuario: no tapa
        public void SinArchivoInvalidoOSinRegistroLocal_NoAvisa(string json)
        {
            Assert.That(Shadows(json), Is.False);
        }

        [TestCase("http://localhost:5572/")]
        [TestCase("http://localhost:5572/mcp")]
        [TestCase("http://127.0.0.1:5572/")]
        public void RegistroEquivalenteAlNuestro_NoAvisa(string url)
        {
            Assert.That(Shadows(Config(Web, Entry(url, ClaudeMcpConfig.ToolTimeoutMs))), Is.False);
        }

        [TestCase("http://localhost:5572/mcp", null)]
        [TestCase("http://localhost:5572/", 60000)]
        [TestCase("http://localhost:5999/", 600000)]
        [TestCase("http://otro:5572/", 600000)]
        public void RegistroAntiguoOConOtroPuerto_Avisa(string url, int? timeout)
        {
            Assert.That(Shadows(Config(Web, Entry(url, timeout))), Is.True);
        }

        [Test]
        public void RegistroDeOtraCarpeta_NoAvisa()
        {
            Assert.That(Shadows(Config(@"C:\Models\Otra\NETModel\web", Entry("http://localhost:1/", null))), Is.False);
        }

        [TestCase("C:/Models/Demo/NETModel/web")]
        [TestCase("c:/models/demo/netmodel/WEB/")]
        [TestCase(@"C:\Models\Demo\NETModel\web\")]
        public void ComparaRutasSinImportarBarraNiMayusculas(string folder)
        {
            Assert.That(Shadows(Config(folder, Entry("http://localhost:5572/", null))), Is.True);
        }

        [Test]
        public void ConfigPath_UsaClaudeConfigDirSiExiste()
        {
            Assert.That(ClaudeLocalRegistration.ConfigPath("cfg", "home"), Is.EqualTo(System.IO.Path.Combine("cfg", ".claude.json")));
            Assert.That(ClaudeLocalRegistration.ConfigPath(null, "home"), Is.EqualTo(System.IO.Path.Combine("home", ".claude.json")));
        }
    }
}
