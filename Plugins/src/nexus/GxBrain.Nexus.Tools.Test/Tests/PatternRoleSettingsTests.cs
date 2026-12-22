using System.Collections.Generic;
using GxBrain.Nexus.Tools.Tools.Patterns;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    // Rol por plantillas reales de los settings (sufijo en vez de prefijo). Sin SDK ni IDE.
    // Fixture armado desde WorkWithPlusSettings.xml: Config > Objects, atributos Selection, DataSelector y
    // TitleFilterServiceProc (cada uno con el marcador <Object>).
    [TestFixture]
    public class PatternRoleSettingsTests
    {
        private const string SettingsXml =
            "<Config xmlns=\"http://schemas.genexus.com/Patterns/Instance\"><Objects " +
            "Selection=\"&lt;Object&gt;WW\" DataSelector=\"&lt;Object&gt;WWDS\" " +
            "TitleFilterServiceProc=\"&lt;Object&gt;WWGetFilterData\" /></Config>";

        private static List<PatternObjectTemplate> DefTemplates() => new List<PatternObjectTemplate>
        {
            new PatternObjectTemplate { Id = "Selection", TypeName = "WebPanel", NameTemplate = "WW{Parent.Name}" },
            new PatternObjectTemplate { Id = "GridDataSelector", TypeName = "DataSelector", NameTemplate = "WW{Parent.Name}DS" },
            new PatternObjectTemplate { Id = "GridTitleFilterProc", TypeName = "Procedure", NameTemplate = "GetWW{Parent.Name}FilterData" },
            new PatternObjectTemplate { Id = "TabGridDataSelector", TypeName = "DataSelector", NameTemplate = "{Parent.Name}DS" },
        };

        [Test]
        public void Settings_ResuelveRolConSufijo()
        {
            var s = PatternSettingsNaming.FromSettingsXml(SettingsXml, DefTemplates());
            var r1 = PatternRoleMatcher.Resolve("WWP_Parameter", "WebPanel", "WWP_ParameterWW", s, DefTemplates());
            Assert.That(r1.Roles, Is.EqualTo(new[] { "Selection" }));
            Assert.That(r1.Source, Is.EqualTo("settings"));
            var r2 = PatternRoleMatcher.Resolve("WWP_Parameter", "Procedure", "WWP_ParameterWWGetFilterData", s, DefTemplates());
            Assert.That(r2.Roles, Is.EqualTo(new[] { "GridTitleFilterProc" }));
            var r3 = PatternRoleMatcher.Resolve("WWP_Parameter", "DataSelector", "WWP_ParameterWWDS", s, DefTemplates());
            Assert.That(r3.Roles, Is.EqualTo(new[] { "GridDataSelector" }));
            Assert.That(r3.Source, Is.EqualTo("settings"));
        }

        [Test]
        public void SinSettings_UsaDefinicion()
        {
            var r = PatternRoleMatcher.Resolve("Cliente", "WebPanel", "WWCliente", new List<PatternObjectTemplate>(), DefTemplates());
            Assert.That(r.Roles, Is.EqualTo(new[] { "Selection" }));
            Assert.That(r.Source, Is.EqualTo("heuristic:name-template"));
            Assert.That(PatternRoleMatcher.Resolve("Cliente", "WebPanel", "Otro", null, DefTemplates()).Roles, Is.Empty);
        }

        [Test]
        public void AtributoAusente_UsaDefaultDelEsquema()
        {
            var s = PatternSettingsNaming.FromSettingsXml("<Config><Objects Selection=\"&lt;Object&gt;WW\"/></Config>", DefTemplates());
            var r = PatternRoleMatcher.Resolve("Cliente", "DataSelector", "ClienteDS", s, DefTemplates());
            Assert.That(r.Roles, Is.EqualTo(new[] { "GridDataSelector" }));
        }

        [Test]
        public void XmlInvalido_NoFalla()
        {
            Assert.That(PatternSettingsNaming.FromSettingsXml("<no", DefTemplates()), Is.Empty);
            Assert.That(PatternSettingsNaming.FromSettingsXml(null, DefTemplates()), Is.Empty);
        }
    }
}
