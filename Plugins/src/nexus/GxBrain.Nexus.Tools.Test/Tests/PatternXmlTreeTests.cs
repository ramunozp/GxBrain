using System.Collections.Generic;
using GxBrain.Nexus.Tools.Tools.Patterns;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    // Normalizador XML -> árbol y deducción de roles: sin SDK ni IDE.
    [TestFixture]
    public class PatternXmlTreeTests
    {
        // Fixture mínimo con la forma de una instancia WW+ (esquema WorkWithPlusInstance.xml).
        private const string Xml =
            "<instance xmlns=\"http://schemas.genexus.com/Patterns/Instance\" name=\"WorkWithPlusCliente\" type=\"Transaction\">" +
              "<level name=\"Cliente\">" +
                "<selection detailRedirection=\"View\">" +
                  "<orders><order name=\"ClienteNombre\"><orderAttribute name=\"ClienteNombre\"/></order></orders>" +
                  "<gridTable>" +
                    "<gridAttribute name=\"ClienteNombre\" width=\"200\"/>" +
                    "<gridAttribute name=\"ClienteEmail\"/>" +
                    "<userAction name=\"Enviar\">Texto</userAction>" +
                  "</gridTable>" +
                "</selection>" +
                "<view name=\"Ver\"/>" +
              "</level>" +
            "</instance>";

        [Test]
        public void Build_Root_ConvierteTipoNombreYAtributos()
        {
            var r = PatternXmlTree.Build(Xml, null, 10, 100);
            Assert.That(r.Error, Is.Null);
            Assert.That(r.Root.type, Is.EqualTo("instance"));
            Assert.That(r.Root.name, Is.EqualTo("WorkWithPlusCliente"));
            Assert.That(r.Root.attributes["type"], Is.EqualTo("Transaction"));
            Assert.That(r.Truncated, Is.False);
            Assert.That(r.NodeCount, Is.EqualTo(11));
        }

        [Test]
        public void Build_Path_DesdeRaizYRelativo()
        {
            var a = PatternXmlTree.Build(Xml, "instance/level/selection", 10, 100);
            var b = PatternXmlTree.Build(Xml, "level/selection", 10, 100);
            Assert.That(a.Root.type, Is.EqualTo("selection"));
            Assert.That(a.Root.attributes["detailRedirection"], Is.EqualTo("View"));
            Assert.That(b.Root.type, Is.EqualTo("selection"));
        }

        [Test]
        public void Build_Path_ConPredicado_YMatchCount()
        {
            var r = PatternXmlTree.Build(Xml, "//gridAttribute[@name='ClienteEmail']", 10, 100);
            Assert.That(r.Error, Is.Null);
            Assert.That(r.Root.name, Is.EqualTo("ClienteEmail"));
            Assert.That(r.MatchCount, Is.EqualTo(1));
        }

        [Test]
        public void Build_PathInexistente_DevuelveError()
        {
            var r = PatternXmlTree.Build(Xml, "level/noExiste", 10, 100);
            Assert.That(r.Error, Does.Contain("no existe"));
            Assert.That(r.Root, Is.Null);
        }

        [Test]
        public void Build_MaxDepth_TruncaYCuentaOmitidos()
        {
            var r = PatternXmlTree.Build(Xml, null, 2, 100);
            Assert.That(r.Truncated, Is.True);
            var level = r.Root.children[0];
            Assert.That(level.type, Is.EqualTo("level"));
            Assert.That(level.children, Is.Null);
            Assert.That(level.childrenOmitted, Is.EqualTo(2));
        }

        [Test]
        public void Build_MaxNodes_TruncaYNoSuperaElLimite()
        {
            var r = PatternXmlTree.Build(Xml, null, 10, 4);
            Assert.That(r.Truncated, Is.True);
            Assert.That(r.NodeCount, Is.LessThanOrEqualTo(4));
        }

        [Test]
        public void Build_TextoDeElemento_SeConserva()
        {
            var r = PatternXmlTree.Build(Xml, "//userAction", 10, 100);
            Assert.That(r.Root.text, Is.EqualTo("Texto"));
        }

        [Test]
        public void Build_XmlInvalido_DevuelveError()
        {
            Assert.That(PatternXmlTree.Build("<a><b></a>", null, 5, 5).Error, Does.Contain("inválido"));
            Assert.That(PatternXmlTree.Build("", null, 5, 5).Error, Is.Not.Null);
        }

        [Test]
        public void SubtreeXml_DevuelveElementoSolicitado()
        {
            var x = PatternXmlTree.SubtreeXml(Xml, "level/view", out var err);
            Assert.That(err, Is.Null);
            Assert.That(x, Does.StartWith("<view"));
        }

        [Test]
        public void Clip_RecortaYAvisa()
        {
            Assert.That(PatternXmlTree.Clip("abcdef", 3, out var c1), Is.EqualTo("abc"));
            Assert.That(c1, Is.True);
            Assert.That(PatternXmlTree.Clip("abc", 3, out var c2), Is.EqualTo("abc"));
            Assert.That(c2, Is.False);
        }

        [Test]
        public void RoleMatcher_DeduceRolPorPlantilla()
        {
            var templates = new List<PatternObjectTemplate>
            {
                new PatternObjectTemplate { Id = "Selection", TypeName = "WebPanel", NameTemplate = "WW{Parent.Name}" },
                new PatternObjectTemplate { Id = "View", TypeName = "WebPanel", NameTemplate = "View{Parent.Name}" },
                new PatternObjectTemplate { Id = "TabTabular", TypeName = "WebComponent", NameTemplate = "{Element.wcname}" },
                new PatternObjectTemplate { Id = "ExportSelection", TypeName = "Procedure", NameTemplate = "ExportWW{Parent.Name}" },
            };
            Assert.That(PatternRoleMatcher.Match("Cliente", "WebPanel", "WWCliente", templates), Is.EqualTo(new[] { "Selection" }));
            Assert.That(PatternRoleMatcher.Match("Cliente", "WebPanel", "ViewCliente", templates), Is.EqualTo(new[] { "View" }));
            Assert.That(PatternRoleMatcher.Match("Cliente", "Procedure", "ExportWWCliente", templates), Is.EqualTo(new[] { "ExportSelection" }));
            Assert.That(PatternRoleMatcher.Match("Cliente", "WebPanel", "OtroPanel", templates), Is.Empty);
            // Marcador genérico: solo coincide por tipo.
            Assert.That(PatternRoleMatcher.Match("Cliente", "WebComponent", "WCTabs", templates), Is.EqualTo(new[] { "TabTabular" }));
        }
    }
}
