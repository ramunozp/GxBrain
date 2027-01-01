using System;
using System.Collections.Generic;
using System.Reflection;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Cortex.Context;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Plugin.Mcp.Protocol;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    // Clientes externos (Claude Code, terminal): mismo camino que el chat. Lógica pura + HandleToolCall.
    [TestFixture]
    public class McpExternalClientTests
    {
        private static readonly DateTime Now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        private static McpToolCallResult Gate(string tool, int? minutesAgo, string origin = null, bool agent = false)
            => McpContextGate.CheckBlocked(tool, null, agent, origin,
                minutesAgo.HasValue ? Now.AddMinutes(-minutesAgo.Value) : (DateTime?)null, Now);

        [TestCase("add_variable")]
        [TestCase("gxbrain_add_variable")]
        [TestCase("validate_plan")]
        [TestCase("apply_plan")]
        [TestCase("copy_variables")]
        public void SinGetContext_Bloquea(string tool)
        {
            var r = Gate(tool, null);
            Assert.That(r, Is.Not.Null);
            Assert.That(r.IsError, Is.True);
            Assert.That(r.Content[0].Text, Is.EqualTo(McpContextGate.RequiredMessage));
        }

        [Test]
        public void GetContextHace10Min_Pasa() => Assert.That(Gate("add_variable", 10, "terminal"), Is.Null);

        [Test]
        public void GetContextHace31Min_Bloquea() => Assert.That(Gate("add_variable", 31, "terminal"), Is.Not.Null);

        [TestCase("chat")]
        [TestCase("CHAT")]
        public void OrigenChat_PasaSiempre(string origin)
        {
            Assert.That(Gate("add_variable", null, origin), Is.Null);
            Assert.That(McpExternalWritePolicy.CheckBlocked("add_variable", null, false, origin, null), Is.Null);
        }

        [Test]
        public void ServidorDeAgente_Pasa()
        {
            Assert.That(Gate("add_variable", null, agent: true), Is.Null);
            Assert.That(McpExternalWritePolicy.CheckBlocked("add_variable", null, true, null, null), Is.Null);
        }

        [Test]
        public void Lectura_Pasa()
        {
            Assert.That(Gate("get_source_part", null), Is.Null);
            Assert.That(McpExternalWritePolicy.CheckBlocked("get_source_part", null, false, null, null), Is.Null);
        }

        [TestCase("add_variable")]
        [TestCase("gxbrain_delete_object")]
        [TestCase("restore_object")]
        public void EscrituraSuelta_Externa_SeRechaza(string tool)
        {
            var r = McpExternalWritePolicy.CheckBlocked(tool, null, false, "terminal", _ => true);
            Assert.That(r.IsError, Is.True);
            Assert.That(r.Content[0].Text, Is.EqualTo(McpExternalWritePolicy.LooseWriteMessage));
        }

        [Test]
        public void ApplyPlan_Externo_SoloPlanIdValidado()
        {
            Func<string, bool> known = id => id == "ok";
            McpToolCallResult Apply(Dictionary<string, object> a)
                => McpExternalWritePolicy.CheckBlocked("apply_plan", a, false, null, known);

            Assert.That(Apply(new Dictionary<string, object> { ["planId"] = "ok" }), Is.Null);
            Assert.That(Apply(new Dictionary<string, object> { ["planId"] = "otro" }), Is.Not.Null);
            Assert.That(Apply(new Dictionary<string, object> { ["actions"] = "[]" }), Is.Not.Null);
            Assert.That(Apply(new Dictionary<string, object> { ["planId"] = "ok", ["actions"] = "[{}]" }), Is.Not.Null);
            Assert.That(Apply(null), Is.Not.Null);
        }

        private sealed class LoggedIn : ILoginService
        {
            public LoginSnapshot Current => new LoginSnapshot { State = LoginState.LoggedIn };
            public bool IsLoggedIn => true;
            public event Action<LoginSnapshot> StateChanged { add { } remove { } }
            public LoginSnapshot StartLogin() => Current;
            public void Logout() { }
            public void ValidateNow() { }
            public void AddObserver(ILoginObserver o) { }
        }

        private sealed class NoTools : IGxToolsWrapper
        {
            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session) => ToolResult.Ok(new { ok = true });
            public IEnumerable<string> GetAvailableToolNames() => new string[0];
            public IEnumerable<ToolSchema> GetToolSchemas() => new ToolSchema[0];
            public bool IsWriteTool(string toolName) => false;
            public IKbTool GetTool(string toolName) => null;
        }

        private static McpToolCallResult Call(McpHttpServer server, string tool, string origin, string arguments = "{}")
        {
            var m = typeof(McpHttpServer).GetMethod("HandleToolCall", BindingFlags.Instance | BindingFlags.NonPublic);
            var args = new object[] { JObject.Parse("{\"name\":\"" + tool + "\",\"arguments\":" + arguments + "}"), origin, null };
            return (McpToolCallResult)m.Invoke(server, args);
        }

        [Test]
        public void Servidor_GetContextHabilita_ValidateYApply_YRegistraActividad()
        {
            var now = Now;
            var server = new McpHttpServer(new NoTools(),
                (p, t, o) => new ContextEnvelope(null, 0, 0, null, "ctx"),
                validatePlan: (a, o) => "validado", applyPlan: a => "aplicado",
                loginService: new LoggedIn(), utcNow: () => now);

            Assert.That(server.LastExternalActivityUtc, Is.Null);
            Assert.That(Call(server, "validate_plan", "terminal").IsError, Is.True);
            Assert.That(server.LastExternalActivityUtc, Is.EqualTo(Now));

            Call(server, "get_context", "terminal");
            Assert.That(Call(server, "validate_plan", "terminal").Content[0].Text, Is.EqualTo("validado"));
            Assert.That(Call(server, "apply_plan", "terminal", "{\"planId\":\"p1\"}").IsError, Is.True);
            server.RegisterValidatedPlan("p1");
            Assert.That(Call(server, "apply_plan", "terminal", "{\"planId\":\"p1\"}").Content[0].Text, Is.EqualTo("aplicado"));

            now = Now.AddMinutes(31);
            Assert.That(Call(server, "apply_plan", "terminal", "{\"planId\":\"p1\"}").IsError, Is.True);
        }
    }
}
