using System.Linq;
using GxBrain.Nexus.Tools.Tools.Design.Import;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxBrain.Nexus.Tools.Tools.UiTools;
using GxBrain.Nexus.Tools.Tools.Xpz;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class WriteToolGuardsTests
    {
        [TestCase(-1, true)]
        [TestCase(0, false)]
        [TestCase(3, false)]
        public void XpzImportOutcome_FailsOnlyOnNegativeCount(int count, bool fails)
        {
            Assert.That(XpzImportOutcome.FailureMessage(count, "'x'") != null, Is.EqualTo(fails));
        }

        [TestCase("Description", "Description")]
        [TestCase("BusinessComponent", "idISBUSINESSCOMPONENT")]
        [TestCase("callprotocol", "CALL_PROTOCOL")]
        [TestCase("NoExiste", null)]
        public void PropertyNameResolver_ResolvesDefinedNamesAndAliases(string requested, string expected)
        {
            var defined = new[] { "Description", "idISBUSINESSCOMPONENT", "CALL_PROTOCOL" };
            Assert.That(PropertyNameResolver.Resolve(requested, defined.Contains), Is.EqualTo(expected));
        }

        [Test]
        public void PropertyNameResolver_UnknownMessageSuggestsSimilarNames()
        {
            var message = PropertyNameResolver.UnknownMessage("Protocol", "WebPanel:X", new[] { "CALL_PROTOCOL", "Name" });
            Assert.That(message, Does.Contain("CALL_PROTOCOL"));
        }

        [Test]
        public void ImporterMarkers_RequireNamePatternAndImporterDescription()
        {
            Assert.That(ImporterMarkers.IsImportedHome("Marca_Home", ImporterMarkers.HomeDescription), Is.True);
            Assert.That(ImporterMarkers.IsImportedHome("Marca_Home", "Pantalla principal"), Is.False);
            Assert.That(ImporterMarkers.IsImportedDso("DSO_Marca", ImporterMarkers.DsoDescriptionPrefix + " url"), Is.True);
            Assert.That(ImporterMarkers.IsImportedDso("DSO_Marca", null), Is.False);
        }

        [Test]
        public void ToolSchemas_DeclareTheirGuards()
        {
            Assert.That(new CleanupDesignTool().Parameters.Single(p => p.Name == "confirm").Required, Is.True);
            Assert.That(new AddMenuOptionTool().Parameters.Single(p => p.Name == "targetObject").Required, Is.True);
            var partName = new GetPartContentTool().Parameters.Single(p => p.Name == "partName").Description;
            Assert.That(partName, Does.Not.Contain("TablePart").And.Not.Contain("IndexPart"));
        }
    }
}
