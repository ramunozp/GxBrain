using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>
    /// Máquina de estados del login con GitHub: NotLoggedIn -> WaitingForCode -> LoggedIn (y de vuelta por
    /// logout, vencimiento, denegación o token revocado). Funciona sin internet si ya hay sesión guardada.
    /// Nunca loguea ni expone el token.
    /// </summary>
    public sealed class LoginService : ILoginService, IDisposable
    {
        private static readonly GxLogger Log = GxLogger.For<LoginService>();

        private readonly ILoginStore _store;
        private readonly GitHubDeviceFlowClient _flow;
        private readonly GitHubIdentityClient _identity;
        private readonly Action<TimeSpan> _retryPause;

        private readonly object _gate = new object();
        private readonly object _startLock = new object();
        private readonly List<ILoginObserver> _observers = new List<ILoginObserver>();
        private LoginSnapshot _current = new LoginSnapshot { State = LoginState.NotLoggedIn };
        private string _token;
        private CancellationTokenSource _pollCts;
        private Task _pollTask;

        public event Action<LoginSnapshot> StateChanged;

        public LoginService(ILoginStore store, GitHubDeviceFlowClient flow, GitHubIdentityClient identity,
            Action<TimeSpan> retryPause = null)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            _identity = identity ?? throw new ArgumentNullException(nameof(identity));
            _retryPause = retryPause ?? (t => Thread.Sleep(t));
        }

        public LoginSnapshot Current { get { lock (_gate) return Clone(_current); } }

        public bool IsLoggedIn { get { lock (_gate) return _current.State == LoginState.LoggedIn; } }

        public void AddObserver(ILoginObserver observer)
        {
            if (observer == null) return;
            lock (_gate) _observers.Add(observer);
        }

        /// <summary>Carga la sesión guardada (si existe). Estado resultante: LoggedIn sin validar online.</summary>
        public void Initialize()
        {
            StoredLogin stored = null;
            try { stored = _store.Load(); }
            catch (Exception ex) { Log.Warn("[Login] No se pudo leer la sesión guardada: " + ex.Message); }

            if (stored == null || string.IsNullOrEmpty(stored.Token))
            {
                Log.Info("[Login] No hay sesión guardada: se requiere iniciar sesión con GitHub.");
                return;
            }
            lock (_gate)
            {
                _token = stored.Token;
                _current = new LoginSnapshot
                {
                    State = LoginState.LoggedIn,
                    Login = stored.Login,
                    Name = stored.Name,
                    AvatarUrl = stored.AvatarUrl,
                    UserId = stored.UserId,
                    ValidatedOnline = false
                };
            }
            Log.Info($"[Login] Sesión guardada cargada para '{stored.Login}' (aún sin validar con GitHub).");
            Raise(null, null);
        }

        public LoginSnapshot StartLogin()
        {
            lock (_startLock)
            {
                lock (_gate)
                {
                    if (_current.State == LoginState.LoggedIn) return Clone(_current);
                    if (_current.State == LoginState.WaitingForCode
                        && _current.CodeExpiresAtUtc.HasValue && _current.CodeExpiresAtUtc.Value > DateTime.UtcNow)
                        return Clone(_current);
                }

                string error;
                var info = _flow.RequestCode(out error);
                if (info == null)
                {
                    Log.Warn("[Login] No se pudo iniciar el device flow: " + error);
                    SetFailure("No se pudo iniciar el login con GitHub: " + error);
                    return Current;
                }

                var cts = new CancellationTokenSource();
                lock (_gate)
                {
                    _pollCts?.Cancel();
                    _pollCts = cts;
                    _current = new LoginSnapshot
                    {
                        State = LoginState.WaitingForCode,
                        UserCode = info.UserCode,
                        VerificationUri = info.VerificationUri,
                        CodeExpiresAtUtc = DateTime.UtcNow.AddSeconds(info.ExpiresInSeconds > 0 ? info.ExpiresInSeconds : 900)
                    };
                }
                Log.Info($"[Login] Esperando autorización en GitHub (código {info.UserCode}, vence en {info.ExpiresInSeconds}s).");
                Raise(null, null);

                _pollTask = Task.Run(() => RunPolling(info, cts));
                return Current;
            }
        }

        public void Logout()
        {
            LoginSnapshot snap;
            lock (_gate)
            {
                _pollCts?.Cancel();
                _pollCts = null;
                _token = null;
                _current = new LoginSnapshot { State = LoginState.NotLoggedIn };
                snap = Clone(_current);
            }
            try { _store.Delete(); }
            catch (Exception ex) { Log.Warn("[Login] No se pudo borrar la credencial guardada: " + ex.Message); }
            Log.Info("[Login] Sesión cerrada por el usuario.");
            Raise(snap, false);
        }

        public void ValidateNow()
        {
            string token;
            lock (_gate)
            {
                if (_current.State != LoginState.LoggedIn || string.IsNullOrEmpty(_token)) return;
                token = _token;
            }

            var r = _identity.GetUser(token);
            switch (r.Status)
            {
                case IdentityStatus.Ok:
                    StoredLogin toSave = null;
                    lock (_gate)
                    {
                        if (_token != token) return; // hubo logout o nuevo login mientras validaba
                        bool changed = _current.Login != r.User.Login || _current.Name != r.User.Name
                                       || _current.AvatarUrl != r.User.AvatarUrl || _current.UserId != r.User.Id;
                        _current.Login = r.User.Login;
                        _current.Name = r.User.Name;
                        _current.AvatarUrl = r.User.AvatarUrl;
                        _current.UserId = r.User.Id;
                        _current.ValidatedOnline = true;
                        _current.LastFailure = null;
                        if (changed) toSave = ToStored(token, r.User);
                    }
                    if (toSave != null) TrySave(toSave);
                    Log.Info($"[Login] Sesión de '{r.User.Login}' validada con GitHub.");
                    Raise(null, true);
                    break;

                case IdentityStatus.Unauthorized:
                    LoginSnapshot snap;
                    lock (_gate)
                    {
                        if (_token != token) return;
                        _token = null;
                        _current = new LoginSnapshot
                        {
                            State = LoginState.NotLoggedIn,
                            LastFailure = "GitHub rechazó la sesión guardada (token revocado o vencido). Inicia sesión de nuevo."
                        };
                        snap = Clone(_current);
                    }
                    try { _store.Delete(); }
                    catch (Exception ex) { Log.Warn("[Login] No se pudo borrar la credencial rechazada: " + ex.Message); }
                    Log.Warn("[Login] GitHub respondió 401 al token guardado: credencial borrada, se pide login de nuevo.");
                    Raise(snap, false);
                    break;

                default:
                    Log.Info($"[Login] No se pudo validar con GitHub ({r.Status}); se mantiene la sesión guardada.");
                    break;
            }
        }

        /// <summary>Espera a que termine el polling en curso (para pruebas). true si no hay polling o terminó a tiempo.</summary>
        public bool WaitForFlow(int timeoutMs)
        {
            var t = _pollTask;
            return t == null || t.Wait(timeoutMs);
        }

        public void Dispose()
        {
            lock (_gate) { _pollCts?.Cancel(); _pollCts = null; }
        }

        // ── polling en segundo plano ─────────────────────────────────────────

        private void RunPolling(DeviceCodeInfo info, CancellationTokenSource cts)
        {
            try
            {
                var r = _flow.WaitForToken(info, cts.Token);
                if (!IsCurrentFlow(cts)) return;

                switch (r.Kind)
                {
                    case DevicePollKind.Success:
                        CompleteLogin(r.AccessToken, cts);
                        break;
                    case DevicePollKind.Expired:
                        Log.Warn("[Login] El código de dispositivo venció sin autorizarse.");
                        FailFlow(cts, "El código venció. Vuelve a iniciar sesión para obtener uno nuevo.");
                        break;
                    case DevicePollKind.Denied:
                        Log.Warn("[Login] El usuario denegó el acceso en GitHub.");
                        FailFlow(cts, "Acceso denegado en GitHub. Vuelve a iniciar sesión si fue un error.");
                        break;
                    case DevicePollKind.Cancelled:
                        break;
                    default:
                        Log.Warn($"[Login] Polling terminó con error '{r.ErrorCode}'.");
                        FailFlow(cts, "GitHub devolvió un error durante el login: " + (r.ErrorDescription ?? r.ErrorCode));
                        break;
                }
            }
            catch (Exception ex)
            {
                Log.Error("[Login] Falla inesperada en el polling del login.", ex);
                if (IsCurrentFlow(cts)) FailFlow(cts, "Falla inesperada durante el login: " + ex.Message);
            }
        }

        private void CompleteLogin(string token, CancellationTokenSource cts)
        {
            IdentityResult id = _identity.GetUser(token);
            if (id.Status == IdentityStatus.Offline || id.Status == IdentityStatus.Error)
            {
                _retryPause(TimeSpan.FromSeconds(2));
                id = _identity.GetUser(token);
            }
            if (id.Status != IdentityStatus.Ok)
            {
                Log.Warn($"[Login] Token obtenido pero no se pudo leer el perfil ({id.Status}).");
                FailFlow(cts, "GitHub autorizó el acceso pero no se pudo leer el perfil. Vuelve a intentarlo.");
                return;
            }

            LoginSnapshot snap;
            lock (_gate)
            {
                if (!ReferenceEquals(_pollCts, cts)) return; // logout durante el último paso
                _token = token;
                _pollCts = null;
                _current = new LoginSnapshot
                {
                    State = LoginState.LoggedIn,
                    Login = id.User.Login,
                    Name = id.User.Name,
                    AvatarUrl = id.User.AvatarUrl,
                    UserId = id.User.Id,
                    ValidatedOnline = true
                };
                snap = Clone(_current);
            }
            TrySave(ToStored(token, id.User));
            Log.Info($"[Login] Sesión iniciada como '{id.User.Login}'.");
            Raise(snap, true);
        }

        private void FailFlow(CancellationTokenSource cts, string message)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_pollCts, cts)) return;
                _pollCts = null;
                _current = new LoginSnapshot { State = LoginState.NotLoggedIn, LastFailure = message };
            }
            Raise(null, null);
        }

        private bool IsCurrentFlow(CancellationTokenSource cts)
        {
            lock (_gate) return ReferenceEquals(_pollCts, cts);
        }

        // ── utilidades ───────────────────────────────────────────────────────

        private void SetFailure(string message)
        {
            lock (_gate)
            {
                if (_current.State == LoginState.LoggedIn) return;
                _current = new LoginSnapshot { State = LoginState.NotLoggedIn, LastFailure = message };
            }
            Raise(null, null);
        }

        private void TrySave(StoredLogin s)
        {
            try { _store.Save(s); }
            catch (Exception ex) { Log.Warn("[Login] No se pudo guardar la sesión (se mantiene solo en memoria): " + ex.Message); }
        }

        private static StoredLogin ToStored(string token, GitHubUser u) => new StoredLogin
        {
            Token = token, Login = u.Login, Name = u.Name, AvatarUrl = u.AvatarUrl, UserId = u.Id
        };

        private static LoginSnapshot Clone(LoginSnapshot s) => new LoginSnapshot
        {
            State = s.State, Login = s.Login, Name = s.Name, AvatarUrl = s.AvatarUrl, UserId = s.UserId,
            UserCode = s.UserCode, VerificationUri = s.VerificationUri, CodeExpiresAtUtc = s.CodeExpiresAtUtc,
            ValidatedOnline = s.ValidatedOnline, LastFailure = s.LastFailure
        };

        /// <summary>Notifica el cambio. observerEvent: null = solo StateChanged; true = OnLoggedIn; false = OnLoggedOut.</summary>
        private void Raise(LoginSnapshot snap, bool? loggedIn)
        {
            var current = snap ?? Current;
            ILoginObserver[] observers;
            lock (_gate) observers = _observers.ToArray();

            try { StateChanged?.Invoke(current); }
            catch (Exception ex) { Log.Warn("[Login] Un suscriptor de StateChanged falló: " + ex.Message); }

            if (loggedIn == null) return;
            foreach (var o in observers)
            {
                try
                {
                    if (loggedIn.Value) o.OnLoggedIn(current); else o.OnLoggedOut(current);
                }
                catch (Exception ex) { Log.Warn("[Login] Un ILoginObserver falló: " + ex.Message); }
            }
        }
    }
}
