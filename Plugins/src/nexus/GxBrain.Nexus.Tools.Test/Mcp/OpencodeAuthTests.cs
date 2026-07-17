using NUnit.Framework;
using Newtonsoft.Json.Linq;
using GxBrain.Nexus.Plugin;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// La API key que el usuario guarda en el chat debe terminar en el auth.json de opencode (donde
    /// opencode realmente la lee), MEZCLADA con los proveedores existentes — no pisándolos.
    /// </summary>
    [TestFixture]
    public class OpencodeAuthTests
    {
        [Test]
        public void BuildMergedAuthJson_ActualizaElProveedor_YConservaLosDemas()
        {
            var existing = @"{
              ""google"":   { ""type"": ""api"", ""key"": ""GKEY"" },
              ""deepseek"": { ""type"": ""api"", ""key"": ""VIEJA"" }
            }";

            var merged = GxBrainCoordinator.BuildMergedAuthJson(existing, "deepseek", "NUEVA");
            var jo = JObject.Parse(merged);

            // deepseek se actualiza con la key nueva, en el formato de opencode.
            Assert.That((string)jo["deepseek"]["key"],  Is.EqualTo("NUEVA"));
            Assert.That((string)jo["deepseek"]["type"], Is.EqualTo("api"));
            // google se conserva intacto.
            Assert.That((string)jo["google"]["key"],    Is.EqualTo("GKEY"));
        }

        [Test]
        public void BuildMergedAuthJson_SinArchivoPrevio_CreaElProveedor()
        {
            var merged = GxBrainCoordinator.BuildMergedAuthJson(null, "deepseek", "K1");
            var jo = JObject.Parse(merged);
            Assert.That((string)jo["deepseek"]["key"],  Is.EqualTo("K1"));
            Assert.That((string)jo["deepseek"]["type"], Is.EqualTo("api"));
        }

        [Test]
        public void BuildMergedAuthJson_JsonCorrupto_NoTira_YEscribeElProveedor()
        {
            var merged = GxBrainCoordinator.BuildMergedAuthJson("{ esto no es json", "google", "K2");
            var jo = JObject.Parse(merged);
            Assert.That((string)jo["google"]["key"], Is.EqualTo("K2"));
        }
    }
}
