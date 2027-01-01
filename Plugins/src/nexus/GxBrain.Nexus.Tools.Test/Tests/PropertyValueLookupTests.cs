using GxBrain.Nexus.Plugin.Mcp.Diff;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>La ventana de diferencias muestra el valor anterior real de la propiedad.</summary>
    [TestFixture]
    public class PropertyValueLookupTests
    {
        private static readonly JObject Data = JObject.Parse(@"{
            'name': 'Codigo', 'type': 'Attribute', 'description': 'Texto anterior', 'module': null,
            'allProperties': [
                { 'name': 'Length', 'value': '30' },
                { 'name': 'ContextualTitle', 'value': '' },
                { 'name': 'idISBUSINESSCOMPONENT', 'value': 'False' }
            ] }");

        [TestCase("Description", "Texto anterior")]
        [TestCase("description", "Texto anterior")]
        [TestCase("Length", "30")]
        [TestCase("length", "30")]
        [TestCase("BusinessComponent", "False")]
        [TestCase("ContextualTitle", PropertyValueLookup.Empty)]
        [TestCase("Type", null)]
        [TestCase("NoExiste", null)]
        public void DevuelveElValorAnterior(string propiedad, string esperado)
            => Assert.That(PropertyValueLookup.Find(Data, propiedad), Is.EqualTo(esperado));

        [Test]
        public void SinDatos_DevuelveNull() => Assert.That(PropertyValueLookup.Find(null, "Length"), Is.Null);
    }
}
