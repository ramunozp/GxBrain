using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    [TestFixture]
    public class AgentReadOnlyProposalTests
    {
        private static ToolCallEntry Rule(string rule) => new ToolCallEntry
        {
            Tool = "add_rule",
            Parameters = new Dictionary<string, object> { { "objectName", "Cliente" }, { "rule", rule } }
        };

        [Test]
        public void Merge_UneEnVivoYFinalesSinRepetir()
        {
            var merged = AgentReadOnlyProposal.Merge(new[] { Rule("a") }, new[] { Rule("a"), Rule("b"), null });

            Assert.That(merged.Select(x => x.Parameters["rule"]), Is.EqualTo(new object[] { "a", "b" }));
        }

        [Test]
        public void Merge_SinNada_DevuelveVacio()
            => Assert.That(AgentReadOnlyProposal.Merge(null, null), Is.Empty);
    }
}
