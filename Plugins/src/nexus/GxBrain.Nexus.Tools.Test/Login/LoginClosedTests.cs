using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Validation;
using GxBrain.Cortex.Context;
using GxBrain.Nexus.Plugin;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Plugin.Mcp.Protocol;
using GxBrain.Nexus.Plugin.Mcp.Runner;
using GxBrain.Nexus.Tools.Login;
using GxBrain.Nexus.Tools.Tools.LoginTools;
using GxBrain.Nexus.Tools.Tools.Registry;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Login
{
    /// <summary>Sin sesión de GitHub GxBrain no hace nada: cada barrera falla cerrada.</summary>
    [TestFixture]
    public class LoginClosedTests
    {
        private sealed class FakeLogin : ILoginService
        {
            public bool LoggedIn;
            public LoginSnapshot Current => new LoginSnapshot { State = LoggedIn ? LoginState.LoggedIn : LoginState.NotLoggedIn };
            public bool IsLoggedIn => LoggedIn;
            public event Action<LoginSnapshot> StateChanged { add { } remove { } }
            public LoginSnapshot StartLogin() => Current;
            public void Logout() => LoggedIn = false;
            public void ValidateNow() { }
            public void AddObserver(ILoginObserver o) { }
        }

        private sealed class SchemaTools : IGxToolsWrapper
        {
            public int Invocations;
            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            { Invocations++; return ToolResult.Ok(new { ok = true }); }
            public IEnumerable<string> GetAvailableToolNames() => new[] { "get_kb_info", LoginToolNames.Login };
            public IEnumerable<ToolSchema> GetToolSchemas() => GetAvailableToolNames()
                .Select(n => new ToolSchema { Name = n, Description = n, Parameters = new List<ToolParameter>() });
            public bool IsWriteTool(string toolName) => false;
            public IKbTool GetTool(string toolName) => null;
        }

        private static readonly SessionContext Session = new SessionContext("test", "Data Source=test");

        private static List<string> ListTools(ILoginService login)
        {
            var server = new McpHttpServer(new SchemaTools(), null, loginService: login);
            var m = typeof(McpHttpServer).GetMethod("BuildToolList", BindingFlags.Instance | BindingFlags.NonPublic);
            return ((McpToolListResult)m.Invoke(server, new object[] { "chat" })).Tools.Select(t => t.Name).ToList();
        }

        [Test]
        public void Guard_SinServicioOSinSesion_Bloquea()
        {
            Assert.That(LoginGuard.IsAllowed(null), Is.False);
            Assert.That(LoginGuard.IsAllowed(new FakeLogin()), Is.False);
            Assert.That(LoginGuard.IsAllowed(new FakeLogin { LoggedIn = true }), Is.True);
        }

        [Test]
        public void ToolsList_SinSesion_PublicaTodas()
        {
            Assert.That(ListTools(new FakeLogin()), Is.EquivalentTo(new[] { "get_kb_info", LoginToolNames.Login }));
            Assert.That(ListTools(null), Is.EquivalentTo(new[] { "get_kb_info", LoginToolNames.Login }));
            Assert.That(ListTools(new FakeLogin { LoggedIn = true }), Does.Contain("get_kb_info"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ContextPrompt_SinSesion_Responde401_YNoArmaContexto(bool sinServicio)
        {
            var built = 0;
            var server = new McpHttpServer(new SchemaTools(), (p, t, o) => { built++; return null; },
                loginService: sinServicio ? null : new FakeLogin());
            server.Start(Session);
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(server.Url + "context/prompt");
                request.Method = "POST";
                request.ContentType = "application/json";
                var body = Encoding.UTF8.GetBytes("{\"prompt\":\"hola\"}");
                using (var s = request.GetRequestStream()) s.Write(body, 0, body.Length);
                var ex = Assert.Throws<WebException>(() => request.GetResponse().Dispose());
                Assert.That(((HttpWebResponse)ex.Response).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
                Assert.That(built, Is.EqualTo(0));
            }
            finally { server.Stop(); }
        }

        [TestCase("loginStart")]
        [TestCase("loginLogout")]
        [TestCase("loginRefresh")]
        [TestCase("loginCopyCode")]
        [TestCase("init")]
        [TestCase("openExternalUrl")]
        public void Panel_SinSesion_PermiteSoloLoLoginNecesario(string type) =>
            Assert.That(PanelLoginPolicy.IsAllowedWithoutLogin(type), Is.True);

        [TestCase("sendPrompt")]
        [TestCase("stopPrompt")]
        [TestCase("confirmPlan")]
        [TestCase("cancelPlan")]
        [TestCase("confirmPhasePlan")]
        [TestCase("confirmDocsSections")]
        [TestCase("newSession")]
        [TestCase("setModel")]
        [TestCase("setReasoningEffort")]
        [TestCase("saveApiKey")]
        [TestCase("saveSettings")]
        [TestCase("checkAuth")]
        [TestCase("getModels")]
        [TestCase("getModel")]
        [TestCase("getServeAuth")]
        [TestCase("chatStarted")]
        [TestCase("chatReset")]
        [TestCase("tipoDesconocido")]
        [TestCase(null)]
        public void Panel_SinSesion_BloqueaElResto(string type) =>
            Assert.That(PanelLoginPolicy.IsAllowedWithoutLogin(type), Is.False);

        [Test]
        public void Serve_SinSesion_NoArranca()
        {
            foreach (var login in new ILoginService[] { null, new FakeLogin() })
                using (var runner = new OpenCodeServeRunner("opencode-inexistente", login))
                {
                    Assert.Throws<InvalidOperationException>(() => runner.EnsureRunning());
                    Assert.Throws<InvalidOperationException>(() => runner.Start());
                    using (var client = new OpenCodeHttpClient(runner, null))
                        Assert.Throws<InvalidOperationException>(() => client.Run(new LlmRunOptions { SessionId = "s" }, "hola"));
                }
        }

        [Test]
        public void Ejecucion_SinSesion_NoEscribeEnLaKb()
        {
            var tools = new SchemaTools();
            var engine = new ExecutionEngine(tools, new RollbackManager(), () => false);
            var r = engine.Execute(Session, new[] { new ToolCallEntry { Tool = "create_object", Parameters = new Dictionary<string, object>() } });
            Assert.That(r.Success, Is.False);
            Assert.That(tools.Invocations, Is.EqualTo(0));
        }

        private sealed class CountingLoader : IAgentLoader
        {
            public int Calls;
            public IReadOnlyList<AgentDefinition> GetAgentsFor(AgentTrigger trigger, string objectType)
            { Calls++; return new List<AgentDefinition>(); }
            public IReadOnlyList<AgentDefinition> All => new List<AgentDefinition>();
            public IReadOnlyList<AgentDefinition> GetUnmarkedAgents() => new List<AgentDefinition>();
        }

        [Test]
        public void Agentes_SinSesion_NoSeDisparan()
        {
            // Sin ejecutar el constructor: necesita Artech.Architecture.UI.Framework, que solo existe dentro de GeneXus.
            var coordinator = FormatterServices.GetUninitializedObject(typeof(GxBrainCoordinator));
            Set(coordinator, "_agentStateLock", new object());
            Set(coordinator, "_recentTriggerDedup", new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase));
            var loader = new CountingLoader();
            Set(coordinator, "_agentLoader", loader);
            Set(coordinator, "_chatStartedForAgents", true);

            Invoke(coordinator, "TriggerAgents", AgentTrigger.OnModify, "Cliente", "Transaction");
            Assert.That(loader.Calls, Is.EqualTo(0));
            // Re-despachos directos (diferidos): RunAgent corta antes de tocar el motor.
            Assert.DoesNotThrow(() => Invoke(coordinator, "RunAgent", new AgentDefinition { Name = "a" }, "Cliente", "Transaction"));

            Set(coordinator, "_login", new FakeLogin { LoggedIn = true });
            Invoke(coordinator, "TriggerAgents", AgentTrigger.OnOpen, "Cliente", "Transaction");
#if GX16
            // GX16: los agentes autónomos no corren nunca (no hay motor LLM interno), ni con sesión.
            Assert.That(loader.Calls, Is.EqualTo(0));
#else
            Assert.That(loader.Calls, Is.EqualTo(1));
#endif
        }

        private static void Set(object target, string field, object value) =>
            target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        private static void Invoke(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);
    }
}
