using System;
using System.IO;
using GxBrain.Nexus.Connect;
using GxBrain.Nexus.Plugin.Mcp.Settings;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Configuración por terminal: validación del servidor (POST /settings) y piezas puras de GxBrain.Connect
    /// (búsqueda del puerto y catálogo de opciones). El diálogo de GeneXus y el HTTP real se prueban en vivo.
    /// </summary>
    [TestFixture]
    public class TerminalSettingsTests
    {
        private static readonly string[] Tones = { "default", "mafalda" };

        private static JObject Normalize(string json, out string error)
            => TerminalSettingsValidator.Normalize(JObject.Parse(json), Tones, out error);

        [TestCase("{\"readonly\":false}", "readonly", false)]
        [TestCase("{\"readonly\":\"no\"}", "readonly", false)]
        [TestCase("{\"READONLY\":\"sí\"}", "readonly", true)]
        [TestCase("{\"enableLogging\":\"1\"}", "enableLogging", true)]
        public void Bool_TextoOTipado_SeNormaliza(string json, string key, bool expected)
        {
            var r = Normalize(json, out var error);
            Assert.That(error, Is.Null);
            Assert.That((bool)r[key], Is.EqualTo(expected));
        }

        [Test]
        public void Valores_SeNormalizan_ConTipoYMayusculasCanonicas()
        {
            var r = Normalize("{\"tone\":\"Mafalda\",\"ENABLELOGGING\":\"no\"}", out var error);

            Assert.That(error, Is.Null);
            Assert.That((string)r["tone"], Is.EqualTo("mafalda"));
            Assert.That(r["enableLogging"].Type, Is.EqualTo(JTokenType.Boolean));
        }

        [TestCase("{}", "No hay cambios")]
        [TestCase("{\"colores\":1}", "no se cambia desde la terminal")]
        [TestCase("{\"readonly\":\"quizas\"}", "true o false")]
        [TestCase("{\"tone\":\"pirata\"}", "Tono")]
        public void ValoresInvalidos_DevuelvenError(string json, string fragment)
        {
            var r = Normalize(json, out var error);
            Assert.That(r, Is.Null);
            Assert.That(error, Does.Contain(fragment));
        }

        // El modelo, el esfuerzo y el idioma los maneja el cliente; lo del chat interno, el panel.
        [TestCase("chatModel")]
        [TestCase("agentModel")]
        [TestCase("setReasoningEffort")]
        [TestCase("language")]
        [TestCase("chatTimeoutSeconds")]
        [TestCase("docsExcludedObjects")]
        public void OpcionesDelClienteODelPanel_NoSeCambianPorTerminal(string key)
        {
            Assert.That(TerminalSettingsValidator.Normalize(new JObject { [key] = "x" }, Tones, out var error), Is.Null);
            Assert.That(error, Does.Contain(key).And.Contain("los maneja el cliente"));
            Assert.That(SettingsCatalog.Find(key), Is.Null);
        }

        [Test]
        public void CatalogoDeConsola_TieneLasMismasClavesQueElServidor()
        {
            Assert.That(SettingsCatalog.All, Has.Count.EqualTo(TerminalSettingsValidator.Keys.Count));
            foreach (var key in TerminalSettingsValidator.Keys)
                Assert.That(SettingsCatalog.Find(key), Is.Not.Null, key);
        }

        [Test]
        public void Catalogo_Display_SiNoYVacios()
        {
            Assert.That(SettingsCatalog.Display(SettingsCatalog.Find("readonly"), new JValue(true)), Is.EqualTo("Sí"));
            Assert.That(SettingsCatalog.Display(SettingsCatalog.Find("readonly"), new JValue(false)), Is.EqualTo("No"));
            Assert.That(SettingsCatalog.Display(SettingsCatalog.Find("tone"), new JValue("")), Is.EqualTo("(vacío)"));
        }

        [Test]
        public void Catalogo_Choices_LeeTonosDeLasOpciones()
        {
            var options = JObject.Parse("{\"tones\":[{\"id\":\"default\",\"name\":\"Normal\"}]}");
            var tones = SettingsCatalog.Choices(SettingsCatalog.Find("tone"), options);
            Assert.That(tones[0].Key, Is.EqualTo("default"));
            Assert.That(tones[0].Value, Is.EqualTo("Normal"));
            Assert.That(SettingsCatalog.ValidValues(SettingsCatalog.Find("tone"), options), Is.EqualTo("default (Normal)"));
            Assert.That(SettingsCatalog.ValidValues(SettingsCatalog.Find("readonly"), options), Is.EqualTo("true (Sí), false (No)"));
        }

        [Test]
        public void PortLocator_EncuentraElPuertoDesdeWebYDesdeSubcarpetas()
        {
            var root = Path.Combine(TestContext.CurrentContext.WorkDirectory, "portlocator-" + Guid.NewGuid().ToString("N"));
            var gxBrain = Path.Combine(root, "CSharpModel", "web", "GxBrain");
            Directory.CreateDirectory(gxBrain);
            Directory.CreateDirectory(Path.Combine(root, "CSharpModel", "web", "otra"));
            File.WriteAllText(Path.Combine(gxBrain, PortLocator.PortFileName), "5954\r\n");
            try
            {
                foreach (var start in new[]
                {
                    gxBrain,
                    Path.Combine(root, "CSharpModel", "web"),
                    Path.Combine(root, "CSharpModel"),
                    Path.Combine(root, "CSharpModel", "web", "otra")
                })
                {
                    var file = PortLocator.FindPortFile(start);
                    Assert.That(PortLocator.ReadPort(file), Is.EqualTo("5954"), start);
                }
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public void PortLocator_PuertoInvalido_DevuelveNull()
        {
            var dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "portlocator-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, PortLocator.PortFileName);
            File.WriteAllText(file, "abc");
            try { Assert.That(PortLocator.ReadPort(file), Is.Null); }
            finally { Directory.Delete(dir, true); }
        }
    }
}
