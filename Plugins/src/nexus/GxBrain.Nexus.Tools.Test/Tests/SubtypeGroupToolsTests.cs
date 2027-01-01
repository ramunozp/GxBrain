using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Tools.Tools.Crud;
using GxBrain.Nexus.Tools.Tools.SubtypeGroup;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>
    /// Tools de SubType Group: lectura de la lista de subtipos, validación sin KB (validateOnly), redirección
    /// de create_object y alta en el gate de escritura. El guardado real en la KB se prueba en vivo.
    /// </summary>
    [TestFixture]
    public class SubtypeGroupToolsTests
    {
        private static readonly SessionContext Session = new SessionContext("test-subtype", "Data Source=test");

        // ── SubtypeSpecParser ────────────────────────────────────────────────

        [TestCase("DestinoPaisId:PaisId, DestinoPaisNombre:PaisNombre")]
        [TestCase("DestinoPaisId : PaisId;DestinoPaisNombre:PaisNombre")]
        [TestCase("DestinoPaisId:PaisId\nDestinoPaisNombre:PaisNombre")]
        [TestCase("[\"DestinoPaisId:PaisId\", \"DestinoPaisNombre:PaisNombre\"]")]
        [TestCase("[{\"name\":\"DestinoPaisId\",\"supertype\":\"PaisId\"},{\"name\":\"DestinoPaisNombre\",\"supertype\":\"PaisNombre\"}]")]
        public void Parser_FormatosValidos_DevuelveDosSubtipos(string raw)
        {
            var list = SubtypeSpecParser.Parse(raw, out var error);

            Assert.That(error, Is.Null);
            Assert.That(list, Has.Count.EqualTo(2));
            Assert.That(list[0].Name, Is.EqualTo("DestinoPaisId"));
            Assert.That(list[0].Supertype, Is.EqualTo("PaisId"));
            Assert.That(list[1].Name, Is.EqualTo("DestinoPaisNombre"));
            Assert.That(list[1].Supertype, Is.EqualTo("PaisNombre"));
        }

        [TestCase("", "vacío")]
        [TestCase("DestinoPaisId", "formato")]
        [TestCase("DestinoPaisId:", "formato")]
        [TestCase("A:PaisId, a:PaisNombre", "repetido")]
        [TestCase("PaisId:PaisId", "sí mismo")]
        [TestCase("[{\"name\":\"A\"}]", "incompleto")]
        [TestCase("[no es json", "JSON")]
        public void Parser_FormatosInvalidos_DevuelveError(string raw, string fragment)
        {
            var list = SubtypeSpecParser.Parse(raw, out var error);

            Assert.That(list, Is.Null);
            Assert.That(error, Does.Contain(fragment));
        }

        // ── validateOnly (sin KB) ────────────────────────────────────────────

        [Test]
        public void CreateSubtypeGroup_ValidateOnly_ConFormatoValido_Ok()
        {
            var r = new CreateSubtypeGroupTool().Execute(Session, P(
                "groupName", "Destino", "description", "País de destino",
                "subtypes", "DestinoPaisId:PaisId", "validateOnly", true));

            Assert.That(r.Success, Is.True, r.Error);
        }

        [Test]
        public void CreateSubtypeGroup_ValidateOnly_ConRepetidos_Falla()
        {
            var r = new CreateSubtypeGroupTool().Execute(Session, P(
                "groupName", "Destino", "description", "País de destino",
                "subtypes", "X:PaisId, X:PaisNombre", "validateOnly", true));

            Assert.That(r.Success, Is.False);
            Assert.That(r.Error, Does.Contain("repetido"));
        }

        [Test]
        public void CreateSubtypeGroup_DescripcionLarga_Falla()
        {
            var r = new CreateSubtypeGroupTool().Execute(Session, P(
                "groupName", "Destino", "description", new string('x', 300),
                "subtypes", "DestinoPaisId:PaisId", "validateOnly", true));

            Assert.That(r.Success, Is.False);
        }

        [Test]
        public void AddSubtype_ValidateOnly_ConFormatoValido_Ok()
        {
            var r = new AddSubtypeTool().Execute(Session, P(
                "groupName", "Destino", "subtypeName", "DestinoCiudadId", "supertype", "CiudadId", "validateOnly", true));

            Assert.That(r.Success, Is.True, r.Error);
        }

        [Test]
        public void AddSubtype_SubtipoIgualAlSupertipo_Falla()
        {
            var r = new AddSubtypeTool().Execute(Session, P(
                "groupName", "Destino", "subtypeName", "CiudadId", "supertype", "CiudadId", "validateOnly", true));

            Assert.That(r.Success, Is.False);
            Assert.That(r.Error, Does.Contain("sí mismo"));
        }

        // ── create_object y metadatos ────────────────────────────────────────

        [TestCase("SubTypeGroup")]
        [TestCase("Group")]
        public void CreateObject_SubTypeGroup_RedirigeACreateSubtypeGroup(string type)
        {
            var r = new CreateObjectTool().Execute(Session, P(
                "objectName", "Destino", "objectType", type, "description", "País de destino"));

            Assert.That(r.Success, Is.False);
            Assert.That(r.Error, Does.Contain("create_subtype_group"));
        }

        [Test]
        public void Tools_LecturaYEscritura_BienMarcadas()
        {
            Assert.That(new GetSubtypeGroupTool().IsReadOnly, Is.True);
            Assert.That(new CreateSubtypeGroupTool().IsReadOnly, Is.False);
            Assert.That(new AddSubtypeTool().IsReadOnly, Is.False);
        }

        [Test]
        public void GateDeEscritura_IncluyeLasToolsQueEscriben()
        {
            Assert.That(McpContextGate.IsWriteTool("create_subtype_group"), Is.True);
            Assert.That(McpContextGate.IsWriteTool("add_subtype"), Is.True);
            Assert.That(McpContextGate.IsWriteTool("get_subtype_group"), Is.False);
        }

        private static Dictionary<string, object> P(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }
    }
}
