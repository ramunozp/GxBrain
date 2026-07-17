using System;
using NUnit.Framework;
using GxBrain.Nexus.Plugin;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Cuando el motor LLM falla (sin API key, sin cuota, etc.) el chat debe mostrar un mensaje CLARO y
    /// NUNCA volcar el contexto. ClassifyLlmError traduce el error real del proveedor a ese mensaje.
    /// </summary>
    [TestFixture]
    public class ChatEngineGuardTests
    {
        [Test]
        public void ClassifyLlmError_Auth401_DiceFaltaApiKey()
        {
            var msg = GxBrainCoordinator.ClassifyLlmError("anthropic/claude-opus-4-8",
                "opencode serve respondió 401: {\"error\":\"unauthorized: invalid_api_key\"}");
            Assert.That(msg.ToLowerInvariant(), Does.Contain("api key"));
            Assert.That(msg, Does.Contain("anthropic/claude-opus-4-8"));
        }

        [Test]
        public void ClassifyLlmError_Cuota429_DiceSinTokens()
        {
            var msg = GxBrainCoordinator.ClassifyLlmError("openai/gpt",
                "429 Too Many Requests: insufficient_quota, check your billing balance");
            Assert.That(msg.ToLowerInvariant(), Does.Contain("cuota").Or.Contain("tokens"));
        }

        [Test]
        public void ClassifyLlmError_Timeout_ModeloPago_DiceNoRespondioATiempo()
        {
            var msg = GxBrainCoordinator.ClassifyLlmError("openai/gpt-4o", "El modelo no respondió en 120 segundos.");
            Assert.That(msg.ToLowerInvariant(), Does.Contain("tiempo configurado").Or.Contain("a tiempo"));
            Assert.That(msg, Does.Not.Contain("CONTEXTO QUE SE ENVIARÍA"));
        }

        [Test]
        public void ClassifyLlmError_Timeout_ModeloFree_MencionaCola()
        {
            var tex = new TimeoutException("El modelo no respondió en 520 segundos.");
            tex.Data["TimeoutSeconds"] = 520;
            var msg = GxBrainCoordinator.ClassifyLlmError("opencode/deepseek-v4-flash-free", tex);
            Assert.That(msg.ToLowerInvariant(), Does.Contain("cola").Or.Contain("gratuito").Or.Contain("free"));
            Assert.That(msg, Does.Contain("deepseek-v4-flash-free"));
        }

        [Test]
        public void ClassifyLlmError_Cuota_ModeloFree_MencionaLimite()
        {
            var msg = GxBrainCoordinator.ClassifyLlmError("openrouter/llama-free", "429 rate_limit exceeded");
            Assert.That(msg.ToLowerInvariant(), Does.Contain("gratuito").Or.Contain("límite").Or.Contain("cuota"));
        }

        [Test]
        public void ClassifyLlmError_OtroError_NoVuelcaContexto()
        {
            var msg = GxBrainCoordinator.ClassifyLlmError("x/y", "connection reset by peer");
            Assert.That(msg, Does.Not.Contain("CONTEXTO QUE SE ENVIARÍA"));
            Assert.That(msg, Does.Not.Contain("## "));
            Assert.That(msg.ToLowerInvariant(), Does.Contain("error").Or.Contain("respondió"));
        }
    }
}
