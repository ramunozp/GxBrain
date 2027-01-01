using System;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Login;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Login
{
    /// <summary>Renovación del token de 8 h con refresh token y límite de 30 días desde el login.</summary>
    [TestFixture]
    public class LoginRefreshTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

        private sealed class Obs : ILoginObserver
        {
            public int In, Out;
            public void OnLoggedIn(LoginSnapshot s) { In++; }
            public void OnLoggedOut(LoginSnapshot s) { Out++; }
        }

        private sealed class NoLock : IDisposable { public void Dispose() { } }

        private static LoginService Make(FakeTransport t, FakeStore store, Func<DateTime> now)
        {
            return new LoginService(store,
                new GitHubDeviceFlowClient(t, "cid", utcNow: now, sleep: (s, ct) => { }),
                new GitHubIdentityClient(t),
                retryPause: _ => { },
                refresher: new GitHubTokenRefresher(t, "cid"),
                acquireRefreshLock: () => new NoLock(),
                utcNow: now);
        }

        private static StoredLogin Saved(string token, string refresh, DateTime? expires, DateTime loggedIn) => new StoredLogin
        {
            Token = token, Login = "octocat", RefreshToken = refresh, AccessExpiresAtUtc = expires, LoggedInAtUtc = loggedIn
        };

        private const string Refreshed =
            "{\"access_token\":\"gho_nuevo\",\"expires_in\":28800,\"refresh_token\":\"ghr_nuevo\",\"refresh_token_expires_in\":15897600,\"token_type\":\"bearer\",\"scope\":\"\"}";

        [Test]
        public void Login_GuardaRefreshVencimientoYFechaDeLogin()
        {
            var t = new FakeTransport();
            var store = new FakeStore();
            t.Enqueue(GitHubDeviceFlowClient.DeviceCodeUrl, 200, Json.DeviceCodeOk);
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200,
                "{\"access_token\":\"gho_a\",\"expires_in\":28800,\"refresh_token\":\"ghr_a\",\"token_type\":\"bearer\",\"scope\":\"\"}");
            t.Enqueue(GitHubIdentityClient.UserUrl, 200, Json.UserOk);
            var svc = Make(t, store, () => T0);
            svc.StartLogin();
            Assert.That(svc.WaitForFlow(5000), Is.True);
            Assert.That(svc.IsLoggedIn, Is.True);
            Assert.That(store.Saved.RefreshToken, Is.EqualTo("ghr_a"));
            Assert.That(store.Saved.AccessExpiresAtUtc, Is.EqualTo(T0.AddHours(8)));
            Assert.That(store.Saved.LoggedInAtUtc, Is.EqualTo(T0));
        }

        [Test]
        public void TokenVencido_SeRenuevaSoloYSeMantieneLaFechaDeLogin()
        {
            var loggedIn = T0.AddDays(-3);
            var store = new FakeStore { Saved = Saved("gho_viejo", "ghr_viejo", T0.AddMinutes(-5), loggedIn) };
            var t = new FakeTransport();
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, Refreshed);
            t.Enqueue(GitHubIdentityClient.UserUrl, 200, Json.UserOk);
            var svc = Make(t, store, () => T0);
            var obs = new Obs();
            svc.AddObserver(obs);
            svc.Initialize();
            svc.ValidateNow();

            Assert.That(svc.IsLoggedIn, Is.True);
            Assert.That(svc.Current.ValidatedOnline, Is.True);
            Assert.That(store.Saved.Token, Is.EqualTo("gho_nuevo"));
            Assert.That(store.Saved.RefreshToken, Is.EqualTo("ghr_nuevo"));
            Assert.That(store.Saved.AccessExpiresAtUtc, Is.EqualTo(T0.AddHours(8)));
            Assert.That(store.Saved.LoggedInAtUtc, Is.EqualTo(loggedIn), "renovar no extiende el plazo de 30 días");
            Assert.That(t.Forms[0]["grant_type"], Is.EqualTo("refresh_token"));
            Assert.That(t.Forms[0]["refresh_token"], Is.EqualTo("ghr_viejo"));
            Assert.That(t.Forms[0].ContainsKey("client_secret"), Is.False);
            Assert.That(obs.Out, Is.EqualTo(0));
        }

        [Test]
        public void Responde401_SeRenuevaYReintenta()
        {
            var store = new FakeStore { Saved = Saved("gho_viejo", "ghr_viejo", T0.AddHours(2), T0.AddDays(-1)) };
            var t = new FakeTransport();
            t.Enqueue(GitHubIdentityClient.UserUrl, 401, "{\"message\":\"Bad credentials\"}");
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, Refreshed);
            t.Enqueue(GitHubIdentityClient.UserUrl, 200, Json.UserOk);
            var svc = Make(t, store, () => T0);
            svc.Initialize();
            svc.ValidateNow();
            Assert.That(svc.IsLoggedIn, Is.True);
            Assert.That(store.Saved.Token, Is.EqualTo("gho_nuevo"));
        }

        [Test]
        public void RefreshRechazado_PideLoginYBorraCredencial()
        {
            var store = new FakeStore { Saved = Saved("gho_viejo", "ghr_viejo", T0.AddMinutes(-5), T0.AddDays(-1)) };
            var t = new FakeTransport();
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200,
                "{\"error\":\"bad_refresh_token\",\"error_description\":\"The refresh token passed is incorrect or expired.\"}");
            var svc = Make(t, store, () => T0);
            var obs = new Obs();
            svc.AddObserver(obs);
            svc.Initialize();
            svc.ValidateNow();
            Assert.That(svc.IsLoggedIn, Is.False);
            Assert.That(store.DeleteCount, Is.EqualTo(1));
            Assert.That(svc.Current.LastFailure, Does.Contain("renovar"));
            Assert.That(obs.Out, Is.EqualTo(1));
        }

        [Test]
        public void SinConexionAlRenovar_ConservaLaSesion()
        {
            var store = new FakeStore { Saved = Saved("gho_viejo", "ghr_viejo", T0.AddMinutes(-5), T0.AddDays(-1)) };
            var t = new FakeTransport { Offline = true };
            var svc = Make(t, store, () => T0);
            svc.Initialize();
            svc.ValidateNow();
            Assert.That(svc.IsLoggedIn, Is.True);
            Assert.That(store.DeleteCount, Is.EqualTo(0));
        }

        [Test]
        public void OtraInstanciaYaRenovo_SeAdoptaSinRenovarOtraVez()
        {
            var store = new FakeStore { Saved = Saved("gho_viejo", "ghr_viejo", T0.AddMinutes(-5), T0.AddDays(-1)) };
            var t = new FakeTransport();
            t.Enqueue(GitHubIdentityClient.UserUrl, 200, Json.UserOk);
            var svc = Make(t, store, () => T0);
            svc.Initialize();
            // Otro GeneXus renovó mientras tanto y guardó su token en el Administrador de credenciales.
            store.Saved = Saved("gho_otro", "ghr_otro", T0.AddHours(8), T0.AddDays(-1));
            svc.ValidateNow();
            Assert.That(svc.IsLoggedIn, Is.True);
            Assert.That(t.Calls.Exists(c => c.Contains(GitHubDeviceFlowClient.AccessTokenUrl)), Is.False, "no debe gastar otro refresh");
            Assert.That(store.Saved.Token, Is.EqualTo("gho_otro"));
        }

        [Test]
        public void TreintaDias_AlArrancar_PideLoginAunqueElTokenSirva()
        {
            var store = new FakeStore { Saved = Saved("gho_a", "ghr_a", T0.AddHours(5), T0.AddDays(-30)) };
            var svc = Make(new FakeTransport(), store, () => T0);
            svc.Initialize();
            Assert.That(svc.IsLoggedIn, Is.False);
            Assert.That(store.DeleteCount, Is.EqualTo(1));
            Assert.That(svc.Current.LastFailure, Does.Contain("30 días"));
        }

        [Test]
        public void TreintaDias_ConGeneXusAbierto_LaValidacionCierraLaSesion()
        {
            var now = T0;
            var store = new FakeStore { Saved = Saved("gho_a", "ghr_a", T0.AddHours(5), T0.AddDays(-29)) };
            var t = new FakeTransport();
            var svc = Make(t, store, () => now);
            var obs = new Obs();
            svc.AddObserver(obs);
            svc.Initialize();
            Assert.That(svc.IsLoggedIn, Is.True);
            now = T0.AddDays(1);
            svc.ValidateNow();
            Assert.That(svc.IsLoggedIn, Is.False);
            Assert.That(obs.Out, Is.EqualTo(1));
            Assert.That(t.Calls.Count, Is.EqualTo(0), "no llama a GitHub: la sesión ya venció por plazo");
        }

        [Test]
        public void SesionDeVersionAnterior_SinFecha_EmpiezaElPlazoHoy()
        {
            var store = new FakeStore { Saved = new StoredLogin { Token = "gho_a", Login = "octocat" } };
            var svc = Make(new FakeTransport(), store, () => T0);
            svc.Initialize();
            Assert.That(svc.IsLoggedIn, Is.True);
            Assert.That(store.Saved.LoggedInAtUtc, Is.EqualTo(T0));
        }

        [Test]
        public void ValidacionPeriodica_NoRepiteOnLoggedIn()
        {
            var store = new FakeStore { Saved = Saved("gho_a", "ghr_a", T0.AddHours(5), T0) };
            var t = new FakeTransport();
            t.Enqueue(GitHubIdentityClient.UserUrl, 200, Json.UserOk);
            t.Enqueue(GitHubIdentityClient.UserUrl, 200, Json.UserOk);
            var svc = Make(t, store, () => T0);
            var obs = new Obs();
            svc.AddObserver(obs);
            svc.Initialize();
            svc.ValidateNow();
            svc.ValidateNow();
            Assert.That(obs.In, Is.EqualTo(1));
        }
    }
}
