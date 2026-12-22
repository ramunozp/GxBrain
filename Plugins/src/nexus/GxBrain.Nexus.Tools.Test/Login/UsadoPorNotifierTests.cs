using System;
using System.IO;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Login;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Login
{
    [TestFixture]
    public class UsadoPorNotifierTests
    {
        private const string Url = "https://ejemplo.invalid/registrar";
        private string _file;
        private int _sent;

        [SetUp]
        public void SetUp()
        {
            _file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "usado-por-" + Guid.NewGuid().ToString("N") + ".json");
            _sent = 0;
        }

        [TearDown]
        public void TearDown() => File.Delete(_file);

        private UsadoPorNotifier Make(string url, Func<int> status) =>
            new UsadoPorNotifier(url, () => "gho_fake_token", new UsadoPorStateFile(_file), (u, t) => { _sent++; return status(); });

        private static LoginSnapshot Snap(bool online = true) =>
            new LoginSnapshot { State = LoginState.LoggedIn, Login = "octocat", ValidatedOnline = online };

        private static void Run(UsadoPorNotifier n, LoginSnapshot s)
        {
            n.OnLoggedIn(s);
            Assert.That(n.WaitForPending(5000), Is.True);
        }

        [Test]
        public void EnviaUnaSolaVezPorDia()
        {
            var n = Make(Url, () => 200);
            Run(n, Snap());
            Run(n, Snap());
            Run(Make(Url, () => 200), Snap());
            Assert.That(_sent, Is.EqualTo(1));
        }

        [Test]
        public void SinUrlOSinHttpsOSinValidarNoEnvia()
        {
            Run(Make("", () => 200), Snap());
            Run(Make("http://ejemplo.invalid/registrar", () => 200), Snap());
            Run(Make(Url, () => 200), Snap(online: false));
            Assert.That(_sent, Is.EqualTo(0));
        }

        [Test]
        public void UnaFallaNoPropagaYSeReintenta()
        {
            Run(Make(Url, () => throw new InvalidOperationException("sin red")), Snap());
            Run(Make(Url, () => 502), Snap());
            Run(Make(Url, () => 200), Snap());
            Assert.That(_sent, Is.EqualTo(3));
        }
    }
}
