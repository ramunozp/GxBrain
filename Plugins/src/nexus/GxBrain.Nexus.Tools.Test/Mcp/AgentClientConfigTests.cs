using GxBrain.Nexus.Connect;
using GxBrain.Nexus.Plugin.Mcp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>Conexión automática de opencode y Codex, y "conectar" para otros clientes.</summary>
    [TestFixture]
    public class AgentClientConfigTests
    {
        private const string Ajeno = "{\"model\":\"x\",\"mcp\":{\"otro\":{\"type\":\"local\",\"command\":[\"a\"]}}}";

        [Test]
        public void OpenCode2_EscribeEnServersYConservaLoAjeno()
        {
            var root = JObject.Parse(OpenCodeMcpConfig.Merge(Ajeno, 5100, 2));

            Assert.That((string)root["model"], Is.EqualTo("x"));
            Assert.That(root["mcp"]["otro"], Is.Not.Null);
            Assert.That(root["mcp"]["gxbrain"], Is.Null);
            var entry = root["mcp"]["servers"]["gxbrain"];
            Assert.That((string)entry["url"], Is.EqualTo("http://localhost:5100"));
            Assert.That((string)entry["headers"]["X-GxBrain-Origin"], Is.EqualTo("terminal"));
        }

        [TestCase(1)]
        [TestCase(null)]
        public void OpenCode1_NoUsaServers_YQuitaElRestoDeOpenCode2(int? major)
        {
            var previo = OpenCodeMcpConfig.Merge(null, 5100, 2);

            var root = JObject.Parse(OpenCodeMcpConfig.Merge(previo, 5100, major));

            Assert.That(root["mcp"]["servers"], Is.Null);
            Assert.That((string)root["mcp"]["gxbrain"]["url"], Is.EqualTo("http://localhost:5100"));
        }

        [Test]
        public void OpenCode_ActualizaElPuertoYNoReescribeSiNoCambia()
        {
            var first = OpenCodeMcpConfig.Merge(Ajeno, 5100, 2);

            Assert.That(OpenCodeMcpConfig.Merge(first, 5100, 2), Is.Null);
            Assert.That(OpenCodeMcpConfig.Merge(first, 5999, 2), Does.Contain("5999").And.Not.Contain("5100"));
        }

        [TestCase("{ no es json")]
        [TestCase("[]")]
        [TestCase("{ // comentario\n }")]
        [TestCase("{\"mcp\":1}")]
        public void OpenCode_Invalido_Lanza(string existing)
        {
            Assert.That(() => OpenCodeMcpConfig.Merge(existing, 5100, 2), Throws.InstanceOf<JsonException>());
        }

        [Test]
        public void OpenCode_QuitarBorraLasDosFormas()
        {
            var quitado = JObject.Parse(OpenCodeMcpConfig.Remove(OpenCodeMcpConfig.Merge(Ajeno, 5100, 2)));

            Assert.That(quitado["mcp"]["servers"], Is.Null);
            Assert.That(quitado["mcp"]["otro"], Is.Not.Null);
        }

        [Test]
        public void OpenCode_SoloConElChatProtegido()
        {
            const string chat = "{\"mcp\":{\"gxbrain\":{\"url\":\"http://localhost:5100\",\"headers\":{\"X-GxBrain-Origin\":\"chat\"}}}}";

            Assert.That(OpenCodeMcpConfig.ChatIsProtected(chat, 5100), Is.True);
            Assert.That(OpenCodeMcpConfig.ChatIsProtected(chat, 5101), Is.False);
            Assert.That(OpenCodeMcpConfig.ChatIsProtected("{}", 5100), Is.False);
        }

        [TestCase(null)]
        [TestCase("")]
        public void Codex_Vacio_CreaElBloque(string existing)
        {
            Assert.That(CodexMcpConfig.TryMerge(existing, 5100, out var merged, out _), Is.True);
            Assert.That(merged, Does.StartWith(CodexMcpConfig.Begin).And.Contain("[mcp_servers.gxbrain]")
                .And.Contain("url = \"http://localhost:5100/\""));
        }

        [Test]
        public void Codex_ConContenido_LoConserva_YActualizaElBloqueAnterior()
        {
            const string existing = "model = \"m\"\r\n[mcp_servers.otro]\r\nurl = \"u\"";

            CodexMcpConfig.TryMerge(existing, 5100, out var first, out _);
            Assert.That(first, Does.StartWith(existing + "\r\n\r\n" + CodexMcpConfig.Begin));

            var conCola = first + "[features]\r\nx = true\r\n";
            CodexMcpConfig.TryMerge(conCola, 5999, out var second, out _);
            Assert.That(second, Does.Contain("5999").And.Not.Contain("5100").And.EndsWith("[features]\r\nx = true\r\n"));
            Assert.That(second.Split(new[] { "[mcp_servers.gxbrain]" }, System.StringSplitOptions.None).Length, Is.EqualTo(2));

            Assert.That(CodexMcpConfig.TryMerge(second, 5999, out var same, out _), Is.True);
            Assert.That(same, Is.Null);
        }

        [TestCase("[mcp_servers.gxbrain]\nurl = \"mio\"\n")]
        [TestCase("[mcp_servers.\"gxbrain\".http_headers]\na = \"b\"\n")]
        [TestCase("[mcp_servers]\ngxbrain = { url = \"mio\" }\n")]
        [TestCase("mcp_servers.gxbrain.url = \"mio\"\n")]
        [TestCase("mcp_servers = { otro = { url = \"u\" } }\n")]
        [TestCase(CodexMcpConfig.Begin + "\n")]
        public void Codex_DefinicionDelUsuario_NoSeToca(string existing)
        {
            Assert.That(CodexMcpConfig.TryMerge(existing, 5100, out var merged, out var reason), Is.False);
            Assert.That(merged, Is.Null);
            Assert.That(reason, Is.Not.Empty);
        }

        [Test]
        public void Codex_TextoMultilineaNoCuentaComoDefinicion()
        {
            const string existing = "nota = \"\"\"\n[mcp_servers.gxbrain]\n\"\"\"\n";

            Assert.That(CodexMcpConfig.TryMerge(existing, 5100, out var merged, out _), Is.True);
            Assert.That(merged, Is.Not.Null);
        }

        [Test]
        public void Conectar_MuestraDireccionTipoNombreYSkill()
        {
            var text = GenericConnectCommand.Describe("5100", "web");

            Assert.That(text, Does.Contain("http://localhost:5100/").And.Contain("HTTP").And.Contain("gxbrain").And.Contain("SKILL.md"));
            Assert.That(text, Does.Contain("\"timeout\": " + ClaudeMcpConfig.ToolTimeoutMs));
        }
    }
}
