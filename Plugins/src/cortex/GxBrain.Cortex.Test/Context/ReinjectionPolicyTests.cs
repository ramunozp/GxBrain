using NUnit.Framework;
using GxBrain.Cortex.Context;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class ReinjectionPolicyTests
    {
        [Test]
        public void Reinjects_WhenAccumulatedTokensReachThreshold_ThenResets()
        {
            var policy = new ReinjectionPolicy(thresholdTokens: 100);

            Assert.That(policy.RegisterTurnAndShouldReinject(40), Is.False, "40 < 100");
            Assert.That(policy.RegisterTurnAndShouldReinject(40), Is.False, "80 < 100");
            Assert.That(policy.RegisterTurnAndShouldReinject(40), Is.True,  "120 >= 100 -> reinyecta");
            Assert.That(policy.RegisterTurnAndShouldReinject(40), Is.False, "reseteó -> 40 < 100");
        }
    }
}
