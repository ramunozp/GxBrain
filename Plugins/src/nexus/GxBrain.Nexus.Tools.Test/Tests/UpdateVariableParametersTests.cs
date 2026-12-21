using System.Linq;
using GxBrain.Nexus.Tools.Tools.Parts;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    // Lógica pura de update_variable (sin SDK ni IDE).
    [TestFixture]
    public class UpdateVariableParametersTests
    {
        [Test]
        public void NoChanges_HasAnyChangeFalse()
        {
            var c = UpdateVariableChangeSet.From(null, 0, 0, "  ");
            Assert.That(c.HasAnyChange, Is.False);
            Assert.That(UpdateVariableChangeSet.NoChangesError, Does.Contain("al menos un cambio"));
        }

        [Test]
        public void OnlyDescription_IsAChange_WithoutType()
        {
            var c = UpdateVariableChangeSet.From(null, 0, 0, "Monto final");
            Assert.That(c.HasAnyChange, Is.True);
            Assert.That(c.ChangesDescription, Is.True);
            Assert.That(c.ChangesType, Is.False);
        }

        [Test]
        public void OnlyType_IsAChange_WithoutDescription()
        {
            var c = UpdateVariableChangeSet.From("Numeric", 12, 2, "");
            Assert.That(c.HasAnyChange, Is.True);
            Assert.That(c.ChangesType && c.ChangesLength && c.ChangesDecimals, Is.True);
            Assert.That(c.ChangesDescription, Is.False);
        }

        [Test]
        public void TypeAndDescription_BothDetected()
        {
            var c = UpdateVariableChangeSet.From("VarChar", 0, 0, "Nombre");
            Assert.That(c.ChangesType && c.ChangesDescription, Is.True);
        }

        [Test]
        public void ToolParameters_DataTypeOptional_DescriptionOptional()
        {
            if (!GxTestEnvironment.IsAvailable) Assert.Inconclusive("GeneXus no disponible — test omitido.");
            var ps = new UpdateVariableTool().Parameters;
            var dt = ps.Single(p => p.Name == "dataType");
            var ds = ps.Single(p => p.Name == "description");
            Assert.That(dt.Required, Is.False);
            Assert.That(ds.Required, Is.False);
        }
    }
}
