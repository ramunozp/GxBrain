using GxBrain.Core.Validation;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Política de corrección: el corrector interno (Sentinel/opencode) solo corre si conduce el chat o un
    /// agente. Un cliente MCP externo (Claude Code, opencode u otro por terminal) corrige por su cuenta.
    /// </summary>
    [TestFixture]
    public class CorrectionPolicyTests
    {
        [TestCase("terminal")]
        [TestCase(null)]
        [TestCase("")]
        [TestCase("opencode")]
        [TestCase("claude")]
        [TestCase("otro-cliente")]
        public void ClienteExterno_NoCorrigeInternamente(string origin)
        {
            Assert.That(CorrectionPolicy.AllowsInternalCorrection(origin, forAgent: false), Is.False);
        }

        [TestCase("chat")]
        [TestCase("CHAT")]
        [TestCase("Chat")]
        public void Chat_SiCorrigeInternamente(string origin)
        {
            Assert.That(CorrectionPolicy.AllowsInternalCorrection(origin, forAgent: false), Is.True);
        }

        [TestCase("terminal")]
        [TestCase(null)]
        [TestCase("opencode")]
        public void Agente_SiCorrigeInternamente_SeaCualSeaElOrigen(string origin)
        {
            Assert.That(CorrectionPolicy.AllowsInternalCorrection(origin, forAgent: true), Is.True);
        }
    }
}
