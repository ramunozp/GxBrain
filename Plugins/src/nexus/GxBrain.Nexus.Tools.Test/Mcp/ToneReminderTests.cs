using System.Collections.Generic;
using GxBrain.Core.Formatting;
using GxBrain.Core.Localization;
using GxBrain.Nexus.Connect;
using Newtonsoft.Json.Linq;
using GxBrain.Core.Tones;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Plugin.Mcp.Protocol;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    [TestFixture]
    public class ToneReminderTests
    {
        private const string Tone = "bugs_bunny";

        [TestCase("es", "Tono activo: ")]
        [TestCase("en", "Active tone: ")]
        [TestCase("pt", "Tom ativo: ")]
        public void For_TextoPorIdioma_ConNombreVisible(string language, string start)
        {
            var text = ToneReminder.For(Tone, language);

            Assert.That(text, Does.StartWith(start + ToneLibrary.Get(Tone).DisplayName));
        }

        [TestCase("es")]
        [TestCase("en")]
        [TestCase("pt")]
        public void For_AlcanceIncluyePensandoYBloquesPropios(string language)
        {
            var text = ToneReminder.For(Tone, language);

            Assert.That(text, Does.Contain("\"pensando\""));
            Assert.That(text, Does.Contain("PARA EL USUARIO"));
            Assert.That(text, Does.Not.Contain("bloques de GxBrain y los datos"));
            Assert.That(GxBrainBlocks.FormatGuide(), Does.Contain("también \"pensando\""));
        }

        [Test]
        public void ConfigCommands_LineaDeTono_SoloSiElServidorLaEnvia()
        {
            var reminder = ToneReminder.For(Tone, "es");

            Assert.That(ConfigCommands.ToneLine(new JObject { ["toneReminder"] = reminder }), Is.EqualTo(reminder));
            Assert.That(ConfigCommands.ToneLine(new JObject { ["toneReminder"] = ToneReminder.For("default", "es") }), Is.Null);
            Assert.That(ConfigCommands.ToneLine(new JObject()), Is.Null);
        }

        [TestCase("es")]
        [TestCase("en")]
        [TestCase("pt")]
        public void SoloLectura_ComandoParaPowerShell(string language)
        {
            Assert.That(Msg.ReadOnlyKeepsPlan(language, "p1"), Does.Contain(@".\gxbrain.cmd config set readonly false"));
        }

        [Test]
        public void InstruccionesMcp_ComandoParaPowerShell()
        {
            Assert.That(McpServerInstructions.Get(), Does.Contain(@".\gxbrain.cmd config"));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("default")]
        [TestCase("tono_inexistente")]
        public void For_SinTonoPropio_SeOmite(string toneId)
        {
            Assert.That(ToneReminder.For(toneId, "es"), Is.Null);
        }

        [TestCase("validate_plan")]
        [TestCase("apply_plan")]
        [TestCase("propose_phases")]
        [TestCase("confirm_phases")]
        [TestCase("get_phase_status")]
        public void Append_ClienteExterno_AgregaBloqueAparte(string tool)
        {
            var result = McpToneReminder.Append(Result(), tool, false, "terminal", "recordatorio");

            Assert.That(result.Content.Count, Is.EqualTo(2));
            Assert.That(result.Content[0].Text, Is.EqualTo("original"));
            Assert.That(result.Content[1].Text, Does.Contain("INSTRUCCIÓN INTERNA").And.EndsWith("recordatorio"));
        }

        [TestCase("apply_plan", false, "chat", "recordatorio")]
        [TestCase("apply_plan", true, "terminal", "recordatorio")]
        [TestCase("get_context", false, "terminal", "recordatorio")]
        [TestCase("apply_plan", false, "terminal", null)]
        public void Append_NoCorresponde_NoCambia(string tool, bool isAgent, string origin, string reminder)
        {
            var result = McpToneReminder.Append(Result(), tool, isAgent, origin, reminder);

            Assert.That(result.Content.Count, Is.EqualTo(1));
        }

        private static McpToolCallResult Result() => new McpToolCallResult
        {
            Content = new List<McpContent> { new McpContent { Type = "text", Text = "original" } }
        };
    }
}
