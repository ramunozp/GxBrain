using GxBrain.Nexus.Tools.Tools.Registry;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class KbObjectPartRegistryTests
    {
        // ── AllTypes ──────────────────────────────────────────────────────────

        [Test]
        public void AllTypes_Contains33OrMoreTypes()
        {
            var types = KbObjectPartRegistry.AllTypes;
            Assert.That(types.Count, Is.GreaterThanOrEqualTo(33),
                $"Se esperaban ≥33 tipos, hay {types.Count}.");
        }

        [TestCase("Procedure")]
        [TestCase("DataProvider")]
        [TestCase("Report")]
        [TestCase("Transaction")]
        [TestCase("BC")]
        [TestCase("WebPanel")]
        [TestCase("WorkPanel")]
        [TestCase("Panel")]
        [TestCase("DataSelector")]
        [TestCase("Table")]
        [TestCase("DataView")]
        [TestCase("URLRewrite")]
        [TestCase("SDT")]
        [TestCase("MasterPage")]
        [TestCase("WorkWith")]
        [TestCase("Query")]
        [TestCase("Domain")]
        [TestCase("Folder")]
        [TestCase("Module")]
        [TestCase("Theme")]
        [TestCase("Menu")]
        [TestCase("ExternalObject")]
        [TestCase("UserControl")]
        [TestCase("API")]
        public void IsKnownType_ReturnsTrueForRegisteredTypes(string type)
        {
            Assert.That(KbObjectPartRegistry.IsKnownType(type), Is.True,
                $"'{type}' debe estar registrado.");
        }

        [Test]
        public void IsKnownType_ReturnsFalseForUnknown()
        {
            Assert.That(KbObjectPartRegistry.IsKnownType("UnknownType"), Is.False);
            Assert.That(KbObjectPartRegistry.IsKnownType(""),             Is.False);
            Assert.That(KbObjectPartRegistry.IsKnownType(null),           Is.False);
        }

        // ── TypesWithSource ───────────────────────────────────────────────────

        [TestCase("Procedure")]
        [TestCase("DataProvider")]
        [TestCase("Report")]
        [TestCase("DataView")]
        public void TypesWithSource_ContainsExpectedTypes(string type)
        {
            Assert.That(KbObjectPartRegistry.TypesWithSource, Does.Contain(type));
        }

        [TestCase("Transaction")]
        [TestCase("WebPanel")]
        [TestCase("SDT")]
        [TestCase("Domain")]
        public void TypesWithSource_DoesNotContainTypesWithoutSource(string type)
        {
            Assert.That(KbObjectPartRegistry.TypesWithSource, Does.Not.Contain(type));
        }

        // ── TypesWithVariables ────────────────────────────────────────────────

        [TestCase("Procedure")]
        [TestCase("DataProvider")]
        [TestCase("Transaction")]
        [TestCase("WebPanel")]
        [TestCase("WorkPanel")]
        [TestCase("Panel")]
        [TestCase("MasterPage")]
        [TestCase("API")]
        public void TypesWithVariables_ContainsExpectedTypes(string type)
        {
            Assert.That(KbObjectPartRegistry.TypesWithVariables, Does.Contain(type));
        }

        [TestCase("SDT")]
        [TestCase("Domain")]
        [TestCase("DataSelector")]
        [TestCase("Folder")]
        public void TypesWithVariables_DoesNotContainTypesWithoutVariables(string type)
        {
            Assert.That(KbObjectPartRegistry.TypesWithVariables, Does.Not.Contain(type));
        }

        // ── TypesWithEvents ───────────────────────────────────────────────────

        [TestCase("Transaction")]
        [TestCase("WebPanel")]
        [TestCase("WorkPanel")]
        [TestCase("Panel")]
        [TestCase("MasterPage")]
        [TestCase("WorkWith")]
        public void TypesWithEvents_ContainsExpectedTypes(string type)
        {
            Assert.That(KbObjectPartRegistry.TypesWithEvents, Does.Contain(type));
        }

        [TestCase("Procedure")]
        [TestCase("DataProvider")]
        [TestCase("API")]
        public void TypesWithEvents_DoesNotContainTypesWithoutEvents(string type)
        {
            Assert.That(KbObjectPartRegistry.TypesWithEvents, Does.Not.Contain(type));
        }

        // ── TypesWithRules ────────────────────────────────────────────────────

        [TestCase("Procedure")]
        [TestCase("DataProvider")]
        [TestCase("Transaction")]
        [TestCase("WebPanel")]
        [TestCase("DataSelector")]
        [TestCase("URLRewrite")]
        public void TypesWithRules_ContainsExpectedTypes(string type)
        {
            Assert.That(KbObjectPartRegistry.TypesWithRules, Does.Contain(type));
        }

        // ── TypesWithTable ────────────────────────────────────────────────────

        [TestCase("Transaction")]
        [TestCase("BC")]
        [TestCase("Table")]
        public void TypesWithTable_ContainsExpectedTypes(string type)
        {
            Assert.That(KbObjectPartRegistry.TypesWithTable, Does.Contain(type));
        }

        [TestCase("Procedure")]
        [TestCase("WebPanel")]
        [TestCase("SDT")]
        public void TypesWithTable_DoesNotContainTypesWithoutTable(string type)
        {
            Assert.That(KbObjectPartRegistry.TypesWithTable, Does.Not.Contain(type));
        }

        // ── HasPart ───────────────────────────────────────────────────────────

        [TestCase("Procedure",    GxPart.Source)]
        [TestCase("Procedure",    GxPart.Rules)]
        [TestCase("Procedure",    GxPart.Variables)]
        [TestCase("Transaction",  GxPart.Events)]
        [TestCase("Transaction",  GxPart.Rules)]
        [TestCase("Transaction",  GxPart.Variables)]
        [TestCase("Transaction",  GxPart.Table)]
        [TestCase("WebPanel",     GxPart.Events)]
        [TestCase("WebPanel",     GxPart.Variables)]
        [TestCase("SDT",          GxPart.Sdt)]
        [TestCase("API",          GxPart.ServiceSource)]
        [TestCase("API",          GxPart.Variables)]
        [TestCase("DataSelector", GxPart.Rules)]
        [TestCase("DataView",     GxPart.Source)]
        [TestCase("URLRewrite",   GxPart.Rules)]
        public void HasPart_ReturnsTrueForValidCombinations(string type, string part)
        {
            Assert.That(KbObjectPartRegistry.HasPart(type, part), Is.True,
                $"'{type}' debería tener '{part}'.");
        }

        [TestCase("Procedure",    GxPart.Events)]
        [TestCase("Procedure",    GxPart.Table)]
        [TestCase("Procedure",    GxPart.Sdt)]
        [TestCase("SDT",          GxPart.Source)]
        [TestCase("SDT",          GxPart.Variables)]
        [TestCase("Domain",       GxPart.Variables)]
        [TestCase("DataSelector", GxPart.Variables)]
        [TestCase("API",          GxPart.Events)]
        [TestCase("Folder",       GxPart.Source)]
        public void HasPart_ReturnsFalseForInvalidCombinations(string type, string part)
        {
            Assert.That(KbObjectPartRegistry.HasPart(type, part), Is.False,
                $"'{type}' NO debería tener '{part}'.");
        }

        // ── ValidatePartForType ───────────────────────────────────────────────

        [TestCase("Procedure",   GxPart.Source)]
        [TestCase("WebPanel",    GxPart.Events)]
        [TestCase("Transaction", GxPart.Rules)]
        [TestCase("SDT",         GxPart.Sdt)]
        [TestCase("API",         GxPart.Variables)]
        public void ValidatePartForType_ReturnsNullForValidCombinations(string type, string part)
        {
            Assert.That(KbObjectPartRegistry.ValidatePartForType(type, part), Is.Null);
        }

        [TestCase("Procedure",   GxPart.Events)]
        [TestCase("SDT",         GxPart.Source)]
        [TestCase("Domain",      GxPart.Variables)]
        [TestCase("API",         GxPart.Events)]
        public void ValidatePartForType_ReturnsErrorForInvalidCombinations(string type, string part)
        {
            var error = KbObjectPartRegistry.ValidatePartForType(type, part);
            Assert.That(error, Is.Not.Null);
            Assert.That(error, Does.Contain(type));
        }

        [Test]
        public void ValidatePartForType_ReturnsErrorForUnknownType()
        {
            var error = KbObjectPartRegistry.ValidatePartForType("UnknownType", GxPart.Source);
            Assert.That(error, Is.Not.Null);
            StringAssert.Contains("desconocido", error);
        }

        // ── GetParts ──────────────────────────────────────────────────────────

        [Test]
        public void GetParts_Procedure_HasThreeParts()
        {
            var parts = KbObjectPartRegistry.GetParts("Procedure");
            Assert.That(parts.Count, Is.EqualTo(3));
            Assert.That(parts, Does.Contain(GxPart.Source));
            Assert.That(parts, Does.Contain(GxPart.Rules));
            Assert.That(parts, Does.Contain(GxPart.Variables));
        }

        [Test]
        public void GetParts_Transaction_HasSixParts()
        {
            var parts = KbObjectPartRegistry.GetParts("Transaction");
            Assert.That(parts.Count, Is.EqualTo(6));
            Assert.That(parts, Does.Contain(GxPart.Table));
            Assert.That(parts, Does.Contain(GxPart.Index));
            Assert.That(parts, Does.Contain(GxPart.Rules));
            Assert.That(parts, Does.Contain(GxPart.Events));
            Assert.That(parts, Does.Contain(GxPart.Variables));
            Assert.That(parts, Does.Contain(GxPart.WebForm));
        }

        [Test]
        public void GetParts_Domain_IsEmpty()
        {
            Assert.That(KbObjectPartRegistry.GetParts("Domain"), Is.Empty);
        }

        [Test]
        public void GetParts_UnknownType_IsEmpty()
        {
            Assert.That(KbObjectPartRegistry.GetParts("UnknownXYZ"), Is.Empty);
        }

        [Test]
        public void GetParts_NullOrEmpty_IsEmpty()
        {
            Assert.That(KbObjectPartRegistry.GetParts(null), Is.Empty);
            Assert.That(KbObjectPartRegistry.GetParts(""),   Is.Empty);
        }

        // ── Consistencia cruzada ──────────────────────────────────────────────

        [Test]
        public void TypesWithSource_SubsetOfAllTypes()
        {
            foreach (var type in KbObjectPartRegistry.TypesWithSource)
                Assert.That(KbObjectPartRegistry.IsKnownType(type), Is.True,
                    $"TypesWithSource contiene tipo no registrado: '{type}'.");
        }

        [Test]
        public void TypesWithVariables_SubsetOfAllTypes()
        {
            foreach (var type in KbObjectPartRegistry.TypesWithVariables)
                Assert.That(KbObjectPartRegistry.IsKnownType(type), Is.True,
                    $"TypesWithVariables contiene tipo no registrado: '{type}'.");
        }

        [Test]
        public void TypesWithEvents_SubsetOfAllTypes()
        {
            foreach (var type in KbObjectPartRegistry.TypesWithEvents)
                Assert.That(KbObjectPartRegistry.IsKnownType(type), Is.True,
                    $"TypesWithEvents contiene tipo no registrado: '{type}'.");
        }

        [Test]
        public void TypesWithRules_SubsetOfAllTypes()
        {
            foreach (var type in KbObjectPartRegistry.TypesWithRules)
                Assert.That(KbObjectPartRegistry.IsKnownType(type), Is.True,
                    $"TypesWithRules contiene tipo no registrado: '{type}'.");
        }

        [Test]
        public void TypesWithTable_SubsetOfAllTypes()
        {
            foreach (var type in KbObjectPartRegistry.TypesWithTable)
                Assert.That(KbObjectPartRegistry.IsKnownType(type), Is.True,
                    $"TypesWithTable contiene tipo no registrado: '{type}'.");
        }
    }
}
