using GxBrain.Nexus.Plugin.Mcp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>Entrada "gxbrain" que GxBrain escribe en web\.mcp.json para que Claude Code se conecte solo.</summary>
    [TestFixture]
    public class ClaudeMcpConfigTests
    {
        [TestCase(null)]
        [TestCase("")]
        [TestCase("  \r\n")]
        public void Merge_SinArchivoPrevio_CreaLaEntrada(string existing)
        {
            var merged = ClaudeMcpConfig.Merge(existing, 5572);

            var entry = JObject.Parse(merged)["mcpServers"]["gxbrain"];
            Assert.That((string)entry["type"], Is.EqualTo("http"));
            Assert.That((string)entry["url"], Is.EqualTo("http://localhost:5572/"));
            Assert.That((int)entry["timeout"], Is.EqualTo(ClaudeMcpConfig.ToolTimeoutMs), "sin timeout, Claude Code corta a los 60 s");
            Assert.That(merged, Does.Not.Contain("\r\n"));
            Assert.That(merged, Does.EndWith("}\n"));
        }

        [Test]
        public void Merge_ConservaOtrosServidoresYClaves()
        {
            const string existing =
                "{\"otra\":1,\"mcpServers\":{\"github\":{\"command\":\"npx\",\"args\":[\"-y\",\"x\"]}}}";

            var root = JObject.Parse(ClaudeMcpConfig.Merge(existing, 5100));

            Assert.That((int)root["otra"], Is.EqualTo(1));
            Assert.That((string)root["mcpServers"]["github"]["command"], Is.EqualTo("npx"));
            Assert.That(((JArray)root["mcpServers"]["github"]["args"]).Count, Is.EqualTo(2));
            Assert.That((string)root["mcpServers"]["gxbrain"]["url"], Is.EqualTo("http://localhost:5100/"));
        }

        [Test]
        public void Merge_MismoPuerto_DevuelveNull()
        {
            var first = ClaudeMcpConfig.Merge(null, 5572);

            Assert.That(ClaudeMcpConfig.Merge(first, 5572), Is.Null);
        }

        [Test]
        public void Merge_PuertoDistinto_ActualizaLaUrl()
        {
            var merged = ClaudeMcpConfig.Merge(ClaudeMcpConfig.Merge(null, 5572), 5999);

            Assert.That((string)JObject.Parse(merged)["mcpServers"]["gxbrain"]["url"], Is.EqualTo("http://localhost:5999/"));
            Assert.That(merged, Does.Not.Contain("5572"));
        }

        [TestCase("{ esto no es json")]
        [TestCase("[]")]
        public void Merge_JsonInvalido_LanzaParaNoPisarElArchivo(string existing)
        {
            Assert.That(() => ClaudeMcpConfig.Merge(existing, 5572), Throws.InstanceOf<JsonException>());
        }
    }
}
