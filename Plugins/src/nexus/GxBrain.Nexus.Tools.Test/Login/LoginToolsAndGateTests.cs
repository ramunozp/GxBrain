using System;
using System.Collections.Generic;
using System.Reflection;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Nexus.Plugin.Mcp.Protocol;
using GxBrain.Nexus.Tools.Tools.LoginTools;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Login
{
    [TestFixture]
    public class LoginToolsAndGateTests
    {
        private sealed class FakeLogin : ILoginService
        {
            public LoginSnapshot Snap = new LoginSnapshot { State = LoginState.NotLoggedIn };
            public int StartCount, LogoutCount;
            public LoginSnapshot Current => Snap;
            public bool IsLoggedIn => Snap.State == LoginState.LoggedIn;
            public event Action<LoginSnapshot> StateChanged { add { } remove { } }
            public LoginSnapshot StartLogin()
            {
                StartCount++;
                Snap = new LoginSnapshot { State = LoginState.WaitingForCode, UserCode = "ABCD-1234", VerificationUri = "https://github.com/login/device" };
                return Snap;
            }
            public void Logout() { LogoutCount++; Snap = new LoginSnapshot { State = LoginState.NotLoggedIn }; }
            public void ValidateNow() { }
            public void AddObserver(ILoginObserver o) { }
        }

        private sealed class FakeTools : IGxToolsWrapper
        {
            public int Invocations;
            public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
            { Invocations++; return ToolResult.Ok(new { ok = true }); }
            public IEnumerable<string> GetAvailableToolNames() => new List<string>();
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => false;
            public IKbTool GetTool(string toolName) => null;
        }

        private static readonly SessionContext Session = new SessionContext("test", "Data Source=test");

        private static McpToolCallResult CallHandleToolCall(McpHttpServer server, string tool)
        {
            var m = typeof(McpHttpServer).GetMethod("HandleToolCall", BindingFlags.Instance | BindingFlags.NonPublic);
            var args = new object[] { JObject.Parse("{\"name\":\"" + tool + "\",\"arguments\":{}}"), "terminal", null };
            return (McpToolCallResult)m.Invoke(server, args);
        }

        [Test]
        public void Gate_SinSesion_BloqueaToolsNormales()
        {
            var r = McpLoginGate.CheckBlocked(new FakeLogin(), "get_kb_info");
            Assert.That(r, Is.Not.Null);
            Assert.That(r.Content[0].Text, Is.EqualTo("GxBrain requiere iniciar sesión con GitHub. Llama a gxbrain_login."));
        }

        [TestCase("gxbrain_login")]
        [TestCase("gxbrain_login_status")]
        [TestCase("gxbrain_whoami")]
        [TestCase("gxbrain_logout")]
        public void Gate_SinSesion_PermiteToolsDeLogin(string tool) =>
            Assert.That(McpLoginGate.CheckBlocked(new FakeLogin(), tool), Is.Null);

        [Test]
        public void Gate_ConSesion_PermiteTodo() =>
            Assert.That(McpLoginGate.CheckBlocked(new FakeLogin { Snap = new LoginSnapshot { State = LoginState.LoggedIn } }, "get_kb_info"), Is.Null);

        [Test]
        public void Gate_SinServicio_Bloquea() =>
            Assert.That(McpLoginGate.CheckBlocked(null, "get_kb_info"), Is.Not.Null);

        [Test]
        public void HandleToolCall_SinSesion_NoEjecutaLaTool()
        {
            var tools = new FakeTools();
            var server = new McpHttpServer(tools, null, loginService: new FakeLogin());
            var r = CallHandleToolCall(server, "get_kb_info");
            Assert.That(r.Content[0].Text, Does.Contain("gxbrain_login"));
            Assert.That(tools.Invocations, Is.EqualTo(0));
        }

        [Test]
        public void HandleToolCall_ConSesion_EjecutaLaTool()
        {
            var tools = new FakeTools();
            var login = new FakeLogin { Snap = new LoginSnapshot { State = LoginState.LoggedIn, Login = "octocat" } };
            var server = new McpHttpServer(tools, null, loginService: login);
            CallHandleToolCall(server, "get_kb_info");
            Assert.That(tools.Invocations, Is.EqualTo(1));
        }

        [Test]
        public void Tool_Login_DevuelveCodigo()
        {
            var login = new FakeLogin();
            var r = new GxBrainLoginTool(login).Execute(Session, new Dictionary<string, object>());
            Assert.That(r.Success, Is.True);
            var j = JObject.FromObject(r.Data);
            Assert.That((string)j["status"], Is.EqualTo("waiting_for_code"));
            Assert.That((string)j["userCode"], Is.EqualTo("ABCD-1234"));
            Assert.That((string)j["verificationUri"], Is.EqualTo("https://github.com/login/device"));
            Assert.That((string)j["instruction"], Does.Contain("gxbrain_login_status"));
        }

        [Test]
        public void Tool_LoginStatus_Logueado()
        {
            var login = new FakeLogin { Snap = new LoginSnapshot { State = LoginState.LoggedIn, Login = "octocat", Name = "The Octocat" } };
            var j = JObject.FromObject(new GxBrainLoginStatusTool(login).Execute(Session, new Dictionary<string, object>()).Data);
            Assert.That((string)j["status"], Is.EqualTo("logged_in"));
            Assert.That((string)j["login"], Is.EqualTo("octocat"));
        }

        [Test]
        public void Tool_WhoAmI_SinSesion_Falla_ConSesion_DevuelveDatos()
        {
            var login = new FakeLogin();
            var tool = new GxBrainWhoAmITool(login);
            Assert.That(tool.Execute(Session, new Dictionary<string, object>()).Success, Is.False);

            login.Snap = new LoginSnapshot { State = LoginState.LoggedIn, Login = "octocat", Name = "N", AvatarUrl = "u", ValidatedOnline = false };
            var r = tool.Execute(Session, new Dictionary<string, object>());
            var j = JObject.FromObject(r.Data);
            Assert.That((string)j["login"], Is.EqualTo("octocat"));
            Assert.That((bool)j["validatedOnline"], Is.False);
        }

        [Test]
        public void Tool_Logout_CierraSesion()
        {
            var login = new FakeLogin { Snap = new LoginSnapshot { State = LoginState.LoggedIn } };
            var r = new GxBrainLogoutTool(login).Execute(Session, new Dictionary<string, object>());
            Assert.That(r.Success, Is.True);
            Assert.That(login.LogoutCount, Is.EqualTo(1));
        }

        [Test]
        public void LasToolsDeLoginSonSoloLectura()
        {
            var login = new FakeLogin();
            foreach (var t in new IKbTool[] { new GxBrainLoginTool(login), new GxBrainLoginStatusTool(login), new GxBrainWhoAmITool(login), new GxBrainLogoutTool(login) })
                Assert.That(t.IsReadOnly, Is.True, t.Name);
        }
    }
}
