using System;
using System.Threading;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Login;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Login
{
    /// <summary>
    /// Sincronización entre instancias por la credencial guardada: un login/logout hecho en el chat de GeneXus, en
    /// Claude (MCP) de otra instancia o en otro GeneXus se refleja en las demás.
    /// </summary>
    [TestFixture]
    public class LoginSyncTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

        private sealed class Obs : ILoginObserver
        {
            public int In, Out;
            public void OnLoggedIn(LoginSnapshot s) { In++; }
            public void OnLoggedOut(LoginSnapshot s) { Out++; }
        }

        private sealed class NoLock : IDisposable { public void Dispose() { } }

        /// <summary>Credencial que no se puede borrar (Credential Manager fallando).</summary>
        private sealed class UndeletableStore : ILoginStore
        {
            public StoredLogin Saved;
            public StoredLogin Load() => Saved;
            public void Save(StoredLogin login) { Saved = login; }
            public void Delete() { throw new InvalidOperationException("no se pudo borrar (prueba)"); }
        }

        private static LoginService Make(FakeTransport t, ILoginStore store, Action<TimeSpan, CancellationToken> sleep = null)
        {
            return new LoginService(store,
                new GitHubDeviceFlowClient(t, "cid", utcNow: () => T0, sleep: sleep ?? ((s, ct) => { })),
                new GitHubIdentityClient(t),
                retryPause: _ => { },
                refresher: new GitHubTokenRefresher(t, "cid"),
                acquireRefreshLock: () => new NoLock(),
                utcNow: () => T0);
        }

        private static StoredLogin Saved(string token, string login = "octocat") => new StoredLogin
        {
            Token = token, Login = login, RefreshToken = "ghr_" + token, AccessExpiresAtUtc = T0.AddHours(6), LoggedInAtUtc = T0.AddDays(-1)
        };

        [Test]
        public void SinSesion_OtraInstanciaIniciaSesion_SeAdoptaAqui()
        {
            var store = new FakeStore();
            var t = new FakeTransport { Offline = true }; // la validación en segundo plano conserva la sesión sin red
            var svc = Make(t, store);
            svc.Initialize();
            int changes = 0;
            svc.StateChanged += s => changes++;
            Assert.That(svc.IsLoggedIn, Is.False);

            store.Saved = Saved("gho_otra");
            svc.SyncWithStore();

            Assert.That(svc.IsLoggedIn, Is.True);
            Assert.That(svc.Current.Login, Is.EqualTo("octocat"));
            Assert.That(changes, Is.GreaterThanOrEqualTo(1), "el panel se entera por StateChanged");
        }

        [Test]
        public void ConSesion_CredencialBorradaEnOtraInstancia_SeCierraAquiSinBorrarDeNuevo()
        {
            var store = new FakeStore { Saved = Saved("gho_a") };
            var svc = Make(new FakeTransport(), store);
            var obs = new Obs();
            svc.AddObserver(obs);
            svc.Initialize();
            Assert.That(svc.IsLoggedIn, Is.True);

            store.Saved = null; // logout en otra instancia
            svc.SyncWithStore();

            Assert.That(svc.IsLoggedIn, Is.False);
            Assert.That(obs.Out, Is.EqualTo(1));
            Assert.That(svc.Current.LastFailure, Does.Contain("otra ventana"));
            Assert.That(store.DeleteCount, Is.EqualTo(0));
        }

        [Test]
        public void SinCambios_NoNotifica()
        {
            var store = new FakeStore { Saved = Saved("gho_a") };
            var svc = Make(new FakeTransport(), store);
            svc.Initialize();
            int changes = 0;
            svc.StateChanged += s => changes++;

            svc.SyncWithStore();
            svc.SyncWithStore();

            Assert.That(changes, Is.EqualTo(0));
            Assert.That(svc.IsLoggedIn, Is.True);
        }

        [Test]
        public void ConSesion_OtraInstanciaRenovoElToken_SeUsaElNuevo()
        {
            var store = new FakeStore { Saved = Saved("gho_viejo") };
            var t = new FakeTransport();
            var svc = Make(t, store);
            svc.Initialize();

            store.Saved = Saved("gho_renovado");
            svc.SyncWithStore();
            Assert.That(svc.IsLoggedIn, Is.True);

            // Si esta instancia siguiera con el token viejo, el logout de aquí no afectaría a la credencial nueva;
            // con el adoptado, un 401 de GitHub termina la sesión y borra la credencial vigente.
            t.Enqueue(GitHubIdentityClient.UserUrl, 401, "{\"message\":\"Bad credentials\"}");
            t.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200, "{\"error\":\"bad_refresh_token\"}");
            svc.ValidateNow();
            Assert.That(t.Forms[0]["refresh_token"], Is.EqualTo("ghr_gho_renovado"), "renueva con el refresh de la credencial adoptada");
        }

        [Test]
        public void DosInstancias_LoginEnUnaYLogoutEnLaOtra()
        {
            var store = new FakeStore();
            var tA = new FakeTransport();
            tA.Enqueue(GitHubDeviceFlowClient.DeviceCodeUrl, 200, Json.DeviceCodeOk);
            tA.Enqueue(GitHubDeviceFlowClient.AccessTokenUrl, 200,
                "{\"access_token\":\"gho_a\",\"expires_in\":28800,\"refresh_token\":\"ghr_a\",\"token_type\":\"bearer\",\"scope\":\"\"}");
            tA.Enqueue(GitHubIdentityClient.UserUrl, 200, Json.UserOk);
            var a = Make(tA, store);   // p. ej. chat de GeneXus
            var b = Make(new FakeTransport { Offline = true }, store); // p. ej. otro GeneXus usado desde Claude
            a.Initialize();
            b.Initialize();

            a.StartLogin();
            Assert.That(a.WaitForFlow(5000), Is.True);
            Assert.That(a.IsLoggedIn, Is.True);

            b.SyncWithStore();
            Assert.That(b.IsLoggedIn, Is.True, "B reconoce el login hecho en A");

            b.Logout();
            a.SyncWithStore();
            Assert.That(a.IsLoggedIn, Is.False, "A reconoce el logout hecho en B");
        }

        [Test]
        public void EsperandoCodigo_OtraInstanciaIniciaSesion_SeAdoptaYSeCancelaElCodigo()
        {
            var store = new FakeStore();
            var t = new FakeTransport();
            t.Enqueue(GitHubDeviceFlowClient.DeviceCodeUrl, 200, Json.DeviceCodeOk);
            // El polling espera hasta que se cancela: así el código sigue vigente hasta que llega el login de la otra instancia.
            var svc = Make(t, store, (s, ct) => ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(30)));
            svc.Initialize();
            svc.StartLogin();
            Assert.That(svc.Current.State, Is.EqualTo(LoginState.WaitingForCode));

            t.Offline = true; // la validación posterior no tiene red: conserva la sesión adoptada
            store.Saved = Saved("gho_otra");
            svc.SyncWithStore();

            Assert.That(svc.IsLoggedIn, Is.True);
            Assert.That(svc.WaitForFlow(5000), Is.True, "el polling del código se cancela");
            Assert.That(svc.IsLoggedIn, Is.True);
        }

        [Test]
        public void TokenDescartadoQueNoSePudoBorrar_NoSeReadopta()
        {
            var store = new UndeletableStore { Saved = Saved("gho_a") };
            var svc = Make(new FakeTransport(), store);
            svc.Initialize();
            svc.Logout(); // el borrado falla: la credencial sigue ahí

            svc.SyncWithStore();
            Assert.That(svc.IsLoggedIn, Is.False);

            store.Saved = Saved("gho_nuevo"); // un login nuevo en otra instancia sí se adopta
            svc.SyncWithStore();
            Assert.That(svc.IsLoggedIn, Is.True);
        }

        [Test]
        public void SesionDeMasDe30Dias_NoSeAdopta()
        {
            var store = new FakeStore();
            var svc = Make(new FakeTransport(), store);
            svc.Initialize();
            var old = Saved("gho_viejo");
            old.LoggedInAtUtc = T0.AddDays(-31);
            store.Saved = old;

            svc.SyncWithStore();

            Assert.That(svc.IsLoggedIn, Is.False);
        }
    }
}
