using System;
using Artech.Genexus.Common;
using GxBrain.Nexus.Tools.Tools.Domains;
using GxBrain.Nexus.Tools.Tools.Parts;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class DomainDefinitionTests
    {
        [TestCase("VarChar(3)", "VARCHAR", 3, null)]
        [TestCase("Numeric(12.2)", "NUMERIC", 12, 2)]
        [TestCase("numeric(10, 4)", "NUMERIC", 10, 4)]
        [TestCase("Date", "DATE", null, null)]
        public void DataType_ParsesTypeLengthAndDecimals(string text, string type, int? length, int? decimals)
        {
            Assert.That(DataTypeSpec.TryParse(text, null, null, null, out var spec), Is.Null);
            Assert.That(spec.Type, Is.EqualTo(Enum.Parse(typeof(eDBType), type)));
            Assert.That(spec.Length, Is.EqualTo(length));
            Assert.That(spec.Decimals, Is.EqualTo(decimals));
        }

        [Test]
        public void DataType_UnknownIsRejected() =>
            Assert.That(DataTypeSpec.TryParse("Texto(3)", null, null, null, out _), Does.Contain("desconocido"));

        [Test]
        public void Mismatch_ReportsWhatWasNotSaved()
        {
            DataTypeSpec.TryParse("VarChar(3)", null, null, null, out var spec);
            Assert.That(spec.Mismatch(eDBType.NUMERIC, 3, 0, false), Does.Contain("tipo"));
            Assert.That(spec.Mismatch(eDBType.VARCHAR, 3, 0, false), Is.Null);
        }

        [Test]
        public void EnumValues_FromListKeepsNameValueDescription()
        {
            var raw = "[{\"name\":\"Aprobado\",\"value\":\"'APR'\",\"description\":\"Aprobado total\"}]";
            Assert.That(EnumValueSpec.TryParse(raw, out var values), Is.Null);
            Assert.That(values[0].Name, Is.EqualTo("Aprobado"));
            Assert.That(values[0].Value, Is.EqualTo("APR"));
            Assert.That(values[0].Description, Is.EqualTo("Aprobado total"));
        }

        [Test]
        public void EnumValues_FromTextDerivesNameWithoutAccents()
        {
            Assert.That(EnumValueSpec.TryParse("REV:En revisión, 1:2da", out var values), Is.Null);
            Assert.That(values[0].Name, Is.EqualTo("EnRevision"));
            Assert.That(values[1].Name, Is.EqualTo("V1"));
        }

        [Test]
        public void EnumValues_ValueLongerThanDomainIsRejected()
        {
            EnumValueSpec.TryParse("LARGO:Uno", out var values);
            Assert.That(EnumValueSpec.Validate(values, eDBType.VARCHAR, 3, 0, false), Does.Contain("largo"));
        }

        [Test]
        public void EnumValues_TextOnNumericIsRejected()
        {
            EnumValueSpec.TryParse("A:Uno", out var values);
            Assert.That(EnumValueSpec.Validate(values, eDBType.NUMERIC, 4, 0, false), Does.Contain("numérico"));
        }

        [TestCase("Combo Box", 2, false)]
        [TestCase("abc", "abc", true)]
        [TestCase(true, true, true)]
        [TestCase("abc", null, false)]
        public void ReadBack_ComparesRequestedAndSaved(object expected, object actual, bool matches) =>
            Assert.That(PropertyReadBack.Matches(expected, actual), Is.EqualTo(matches));
    }
}
