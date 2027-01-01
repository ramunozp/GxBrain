using GxBrain.Core.Tools;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class ActionTargetSdkTypeTests
    {
        [TestCase("SubTypeGroup", "Group")]
        [TestCase("Sub Type Group", "Group")]
        [TestCase("BC", "Transaction")]
        [TestCase("Transaction", "Transaction")]
        [TestCase("Procedure", "Procedure")]
        public void SdkTypeName_LlevaAlNombreDelDescriptor(string tipoPlan, string esperado)
        {
            Assert.That(ActionTarget.SdkTypeName(tipoPlan), Is.EqualTo(esperado));
        }

        [Test]
        public void SameSdkType_GrupoDelPlanCoincideConElDescriptor()
        {
            Assert.That(ActionTarget.SameSdkType("Group", "SubTypeGroup"), Is.True);
            Assert.That(ActionTarget.SameSdkType("Group", null), Is.True);
            Assert.That(ActionTarget.SameSdkType("Transaction", "SubTypeGroup"), Is.False);
        }
    }
}
