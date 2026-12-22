using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Login;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Login
{
    [TestFixture]
    public class LoginServiceTests
    {
        private sealed class Obs : ILoginObserver
        {
            public int In, Out;
            public void OnLoggedIn(LoginSnapshot s) { In++; }
            public void OnLoggedOut(LoginSnapshot s) { Out++; }
        }

        private static LoginService Make(FakeTransport t, FakeStore store)
        {
            return new LoginService(store,
                new GitHubDeviceFlowClient(t, "cid", sleep: (s, ct) => { }),
                new GitHubIdentityClient(t),
                retryPause: _ => { });
        }

        private static void EnqueueFullFlow(FakeTransport t)
        {
            t.Enqueue(GitHubDeviceFlowClient.DeviceCodeUrl, 200, Json.DeviceCodeOk);
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, Json.Pending);
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, Json.TokenOk);
            t.Enqueue(GitHubIdentityClient.UserUrl, 200, Json.UserOk);
        }

        [Test]
        public void SinSesionGuardada_EstadoNoLogueado()
        {
            var svc = Make(new FakeTransport(), new FakeStore());
            svc.Initialize();
            Assert.That(svc.Current.State, Is.EqualTo(LoginState.NotLoggedIn));
            Assert.That(svc.IsLoggedIn, Is.False);
        }

        [Test]
        public void FlujoCompleto_NoLogueado_EsperandoCodigo_Logueado_YGuarda()
        {
            var t = new FakeTransport();
            var store = new FakeStore();
            EnqueueFullFlow(t);
            var svc = Make(t, store);
            var obs = new Obs();
            svc.AddObserver(obs);
            svc.Initialize();

            var states = new List<LoginState>();
            svc.StateChanged += s => states.Add(s.State);

            var snap = svc.StartLogin();
            Assert.That(snap.State == LoginState.WaitingForCode || snap.State == LoginState.LoggedIn);
            Assert.That(svc.WaitForFlow(5000), Is.True);

            Assert.That(svc.Current.State, Is.EqualTo(LoginState.LoggedIn));
            Assert.That(svc.Current.Login, Is.EqualTo("octocat"));
            Assert.That(svc.Current.Name, Is.EqualTo("The Octocat"));
            Assert.That(svc.Current.ValidatedOnline, Is.True);
            Assert.That(states, Does.Contain(LoginState.WaitingForCode));
            Assert.That(states[states.Count - 1], Is.EqualTo(LoginState.LoggedIn));
            Assert.That(store.Saved.Token, Is.EqualTo("gho_fake_token"));
            Assert.That(store.Saved.Login, Is.EqualTo("octocat"));
            Assert.That(obs.In, Is.EqualTo(1));
        }

        [Test]
        public void StartLogin_DevuelveCodigoYUri()
        {
            var t = new FakeTransport();
            t.Enqueue(GitHubDeviceFlowClient.DeviceCodeUrl, 200, Json.DeviceCodeOk);
            // el polling quedará sin respuestas encoladas: se cancela con Logout antes de usarlas
            var svc = Make(t, new FakeStore());
            svc.Initialize();
            var snap = svc.StartLogin();
            Assert.That(snap.UserCode, Is.EqualTo("ABCD-1234"));
            Assert.That(snap.VerificationUri, Is.EqualTo("https://github.com/login/device"));
            svc.Logout();
            svc.WaitForFlow(5000);
        }

        [Test]
        public void StartLogin_SinRed_QuedaNoLogueadoConMotivo()
        {
            var svc = Make(new FakeTransport { Offline = true }, new FakeStore());
            svc.Initialize();
            var snap = svc.StartLogin();
            Assert.That(snap.State, Is.EqualTo(LoginState.NotLoggedIn));
            Assert.That(snap.LastFailure, Is.Not.Null);
        }

        [Test]
        public void Denegado_VuelveANoLogueadoConMotivo()
        {
            var t = new FakeTransport();
            t.Enqueue(GitHubDeviceFlowClient.DeviceCodeUrl, 200, Json.DeviceCodeOk);
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, "{\"error\":\"access_denied\"}");
            var svc = Make(t, new FakeStore());
            svc.Initialize();
            svc.StartLogin();
            Assert.That(svc.WaitForFlow(5000), Is.True);
            Assert.That(svc.Current.State, Is.EqualTo(LoginState.NotLoggedIn));
            Assert.That(svc.Current.LastFailure, Does.Contain("denegado"));
        }

        [Test]
        public void CodigoVencido_VuelveANoLogueadoConMotivo()
        {
            var t = new FakeTransport();
            t.Enqueue(GitHubDeviceFlowClient.DeviceCodeUrl, 200, Json.DeviceCodeOk);
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, "{\"error\":\"expired_token\"}");
            var svc = Make(t, new FakeStore());
            svc.Initialize();
            svc.StartLogin();
            Assert.That(svc.WaitForFlow(5000), Is.True);
            Assert.That(svc.Current.State, Is.EqualTo(LoginState.NotLoggedIn));
            Assert.That(svc.Current.LastFailure, Does.Contain("venció"));
        }

        [Test]
        public void SesionGuardada_SinInternet_SigueLogueada()
        {
            var store = new FakeStore { Saved = new StoredLogin { Token = "tok", Login = "octocat", Name = "The Octocat" } };
            var t = new FakeTransport { Offline = true };
            var svc = Make(t, store);
            svc.Initialize();
            Assert.That(svc.IsLoggedIn, Is.True);
            Assert.That(svc.Current.ValidatedOnline, Is.False);
            svc.ValidateNow();
            Assert.That(svc.IsLoggedIn, Is.True, "sin conexión no se pierde la sesión");
            Assert.That(svc.Current.ValidatedOnline, Is.False);
            Assert.That(store.DeleteCount, Is.EqualTo(0));
        }

        [Test]
        public void SesionGuardada_ConInternet_SeValidaYActualizaPerfil()
        {
            var store = new FakeStore { Saved = new StoredLogin { Token = "tok", Login = "octocat", Name = "viejo" } };
            var t = new FakeTransport();
            t.Enqueue(GitHubIdentityClient.UserUrl, 200, Json.UserOk);
            var svc = Make(t, store);
            svc.Initialize();
            svc.ValidateNow();
            Assert.That(svc.Current.ValidatedOnline, Is.True);
            Assert.That(svc.Current.Name, Is.EqualTo("The Octocat"));
            Assert.That(store.Saved.Name, Is.EqualTo("The Octocat"));
        }

        [Test]
        public void SesionGuardada_GitHubResponde401_BorraYPideLoginDeNuevo()
        {
            var store = new FakeStore { Saved = new StoredLogin { Token = "tok", Login = "octocat" } };
            var t = new FakeTransport();
            t.Enqueue(GitHubIdentityClient.UserUrl, 401, "{\"message\":\"Bad credentials\"}");
            var svc = Make(t, store);
            var obs = new Obs();
            svc.AddObserver(obs);
            svc.Initialize();
            svc.ValidateNow();
            Assert.That(svc.IsLoggedIn, Is.False);
            Assert.That(store.Saved, Is.Null);
            Assert.That(store.DeleteCount, Is.EqualTo(1));
            Assert.That(svc.Current.LastFailure, Is.Not.Null);
            Assert.That(obs.Out, Is.EqualTo(1));
        }

        [Test]
        public void SesionGuardada_GitHub500_ConservaSesion()
        {
            var store = new FakeStore { Saved = new StoredLogin { Token = "tok", Login = "octocat" } };
            var t = new FakeTransport();
            t.Enqueue(GitHubIdentityClient.UserUrl, 500, "oops");
            var svc = Make(t, store);
            svc.Initialize();
            svc.ValidateNow();
            Assert.That(svc.IsLoggedIn, Is.True);
            Assert.That(store.DeleteCount, Is.EqualTo(0));
        }

        [Test]
        public void Logout_BorraCredencialYNotifica()
        {
            var store = new FakeStore { Saved = new StoredLogin { Token = "tok", Login = "octocat" } };
            var svc = Make(new FakeTransport(), store);
            var obs = new Obs();
            svc.AddObserver(obs);
            svc.Initialize();
            svc.Logout();
            Assert.That(svc.IsLoggedIn, Is.False);
            Assert.That(store.Saved, Is.Null);
            Assert.That(obs.Out, Is.EqualTo(1));
        }

        [Test]
        public void SnapshotNoExponeToken()
        {
            var store = new FakeStore { Saved = new StoredLogin { Token = "SECRETO", Login = "octocat" } };
            var svc = Make(new FakeTransport(), store);
            svc.Initialize();
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(svc.Current);
            Assert.That(json, Does.Not.Contain("SECRETO"));
        }
    }
}
