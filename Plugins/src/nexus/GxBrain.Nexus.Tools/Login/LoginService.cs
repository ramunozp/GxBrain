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
    /// El access token de GitHub vence a las 8 horas: se renueva solo con el refresh token. A los 30 días del
    /// inicio de sesión (se use o no GxBrain) se pide login de nuevo. Nunca loguea ni expone el token.
    /// </summary>
    public sealed class LoginService : ILoginService, IDisposable
    {
        private static readonly GxLogger Log = GxLogger.For<LoginService>();

        /// <summary>Duración máxima de una sesión desde el login (las renovaciones no la extienden).</summary>
        public static readonly TimeSpan MaxSessionAge = TimeSpan.FromDays(30);

        /// <summary>Margen antes del vencimiento del access token en que ya se renueva.</summary>
        public static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(10);

        private static readonly TimeSpan RefreshLockTimeout = TimeSpan.FromSeconds(30);

        private readonly ILoginStore _store;
        private readonly GitHubDeviceFlowClient _flow;
        private readonly GitHubIdentityClient _identity;
        private readonly GitHubTokenRefresher _refresher;
        private readonly Func<IDisposable> _acquireRefreshLock;
        private readonly Func<DateTime> _utcNow;
        private readonly Action<TimeSpan> _retryPause;

        private readonly object _gate = new object();
        private readonly object _startLock = new object();
        // Serializa "cambio en memoria + escritura de la credencial" contra SyncWithStore: sin esto, la sincronización
        // podría ver el estado a medio camino (p. ej. memoria ya cerrada y credencial aún sin borrar) y revertirlo.
        private readonly object _syncLock = new object();
        private Timer _storeSync;
        // Último token que esta instancia descartó (logout, 401, rechazo): si no se pudo borrar de la credencial,
        // la sincronización no debe volver a adoptarlo.
        private string _discardedToken;
        private readonly List<ILoginObserver> _observers = new List<ILoginObserver>();
        private LoginSnapshot _current = new LoginSnapshot { State = LoginState.NotLoggedIn };
        private string _token;
        private StoredLogin _stored;
        private CancellationTokenSource _pollCts;
        private Task _pollTask;
        private Timer _periodic;
        private int _validating;

        public event Action<LoginSnapshot> StateChanged;

        public LoginService(ILoginStore store, GitHubDeviceFlowClient flow, GitHubIdentityClient identity,
            Action<TimeSpan> retryPause = null, GitHubTokenRefresher refresher = null,
            Func<IDisposable> acquireRefreshLock = null, Func<DateTime> utcNow = null)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            _identity = identity ?? throw new ArgumentNullException(nameof(identity));
            _retryPause = retryPause ?? (t => Thread.Sleep(t));
            _refresher = refresher;
            _acquireRefreshLock = acquireRefreshLock ?? (() => NamedMutexLock.Acquire(NamedMutexLock.RefreshMutexName, RefreshLockTimeout));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        /// <summary>Últimos 8 caracteres del token: GitHub muestra lo mismo en el registro de seguridad ("ending in ...").</summary>
        private static string TokenSuffix(string token) =>
            string.IsNullOrEmpty(token) ? "(vacío)" : token.Substring(Math.Max(0, token.Length - 8));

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
            lock (_syncLock) InitializeCore();
        }

        private void InitializeCore()
        {
            StoredLogin stored = null;
            try { stored = _store.Load(); }
            catch (Exception ex) { Log.Warn("[Login] No se pudo leer la sesión guardada: " + ex.Message); }

            if (stored == null || string.IsNullOrEmpty(stored.Token))
            {
                Log.Info("[Login] No hay sesión guardada: se requiere iniciar sesión con GitHub.");
                return;
            }

            var now = _utcNow();
            if (!stored.LoggedInAtUtc.HasValue)
            {
                // Sesión guardada por una versión anterior (sin fecha de login): el plazo de 30 días parte hoy.
                stored.LoggedInAtUtc = now;
                TrySave(stored);
            }
            if (IsTooOld(stored, now))
            {
                TryDelete();
                Log.Info($"[Login] La sesión de '{stored.Login}' cumplió {MaxSessionAge.TotalDays:0} días (login {stored.LoggedInAtUtc:yyyy-MM-dd HH:mm} UTC): se pide login de nuevo.");
                lock (_gate) _current = new LoginSnapshot { State = LoginState.NotLoggedIn, LastFailure = SessionTooOldMessage };
                Raise(null, null);
                return;
            }

            lock (_gate)
            {
                _token = stored.Token;
                _stored = stored.Copy();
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
            Log.Info($"[Login] Sesión guardada cargada para '{stored.Login}' (aún sin validar con GitHub; "
                     + $"token vence {Fmt(stored.AccessExpiresAtUtc)}, refresh={(string.IsNullOrEmpty(stored.RefreshToken) ? "no" : "sí")}).");
            Raise(null, null);
        }

        /// <summary>
        /// Valida (y renueva si hace falta) cada <paramref name="period"/>. Así se cumple el límite de 30 días
        /// aunque GeneXus quede abierto, y el token se renueva antes de vencer.
        /// </summary>
        public void StartPeriodicValidation(TimeSpan period)
        {
            lock (_gate)
            {
                _periodic?.Dispose();
                _periodic = new Timer(_ => PeriodicTick(), null, period, period);
            }
        }

        private void PeriodicTick()
        {
            try { ValidateNow(); }
            catch (Exception ex) { Log.Error("[Login] Falla en la validación periódica de la sesión.", ex); }
        }

        /// <summary>
        /// Relee la credencial guardada cada <paramref name="period"/>: un login o logout hecho en otra instancia
        /// (otro GeneXus, GX16/GX18) se refleja en esta sin reiniciar.
        /// </summary>
        public void StartStoreSync(TimeSpan period)
        {
            lock (_gate)
            {
                _storeSync?.Dispose();
                _storeSync = new Timer(_ => StoreSyncTick(), null, period, period);
            }
        }

        private void StoreSyncTick()
        {
            try { SyncWithStore(); }
            catch (Exception ex) { Log.Error("[Login] Falla al sincronizar con la sesión guardada.", ex); }
        }

        private const string ClosedElsewhereMessage =
            "La sesión de GitHub se cerró en otra ventana de GxBrain. Inicia sesión de nuevo.";

        /// <summary>
        /// Compara la sesión en memoria con la credencial guardada (compartida por todas las instancias del usuario de
        /// Windows) y adopta la de la credencial: login en otra instancia → sesión iniciada aquí; credencial borrada
        /// → sesión cerrada aquí; token distinto (renovación o login nuevo) → se usa ese.
        /// </summary>
        public void SyncWithStore()
        {
            LoginSnapshot snap = null;
            bool? observerEvent = null;
            bool validate = false;

            lock (_syncLock)
            {
                StoredLogin disk;
                try { disk = _store.Load(); }
                catch (Exception ex) { Log.Warn("[Login] Sincronización: no se pudo leer la sesión guardada: " + ex.Message); return; }

                bool diskHas = disk != null && !string.IsNullOrEmpty(disk.Token);
                var now = _utcNow();

                lock (_gate)
                {
                    if (_current.State == LoginState.LoggedIn)
                    {
                        if (!diskHas)
                        {
                            _discardedToken = _token;
                            _token = null;
                            _stored = null;
                            _current = new LoginSnapshot { State = LoginState.NotLoggedIn, LastFailure = ClosedElsewhereMessage };
                            snap = Clone(_current);
                            observerEvent = false;
                            Log.Info("[Login] La credencial guardada ya no existe (logout en otra instancia): se cierra la sesión aquí.");
                        }
                        else if (disk.Token != _token && disk.Token != _discardedToken)
                        {
                            bool otherUser = !string.Equals(disk.Login, _current.Login, StringComparison.OrdinalIgnoreCase);
                            _token = disk.Token;
                            _stored = disk.Copy();
                            _current.Login = disk.Login;
                            _current.Name = disk.Name;
                            _current.AvatarUrl = disk.AvatarUrl;
                            _current.UserId = disk.UserId;
                            if (otherUser) _current.ValidatedOnline = false;
                            snap = Clone(_current);
                            validate = otherUser;
                            Log.Info($"[Login] Otra instancia cambió la sesión guardada: se adopta el token ...{TokenSuffix(disk.Token)} de '{disk.Login}'.");
                        }
                    }
                    else if (diskHas && disk.Token != _discardedToken && !IsTooOld(disk, now))
                    {
                        // Sin sesión (o esperando código): otra instancia inició sesión.
                        _pollCts?.Cancel();
                        _pollCts = null;
                        _token = disk.Token;
                        _stored = disk.Copy();
                        _current = new LoginSnapshot
                        {
                            State = LoginState.LoggedIn,
                            Login = disk.Login,
                            Name = disk.Name,
                            AvatarUrl = disk.AvatarUrl,
                            UserId = disk.UserId,
                            ValidatedOnline = false
                        };
                        snap = Clone(_current);
                        validate = true;
                        Log.Info($"[Login] Sesión iniciada en otra instancia de GxBrain como '{disk.Login}': se adopta aquí (token ...{TokenSuffix(disk.Token)}).");
                    }
                }
            }

            if (snap == null) return;
            // Igual que al cargar la sesión guardada: StateChanged ahora; OnLoggedIn lo da la validación con GitHub.
            Raise(snap, observerEvent);
            if (validate) Task.Run(() =>
            {
                try { ValidateNow(); }
                catch (Exception ex) { Log.Error("[Login] Falla al validar la sesión adoptada de otra instancia.", ex); }
            });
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
            lock (_syncLock)
            {
                lock (_gate)
                {
                    _pollCts?.Cancel();
                    _pollCts = null;
                    if (!string.IsNullOrEmpty(_token)) _discardedToken = _token;
                    _token = null;
                    _stored = null;
                    _current = new LoginSnapshot { State = LoginState.NotLoggedIn };
                    snap = Clone(_current);
                }
                TryDelete();
            }
            Log.Info("[Login] Sesión cerrada por el usuario.");
            Raise(snap, false);
        }

        public void ValidateNow()
        {
            // Un solo ciclo de validación a la vez (arranque, timer periódico y gxbrain_whoami pueden coincidir).
            if (Interlocked.CompareExchange(ref _validating, 1, 0) != 0) return;
            try { ValidateCore(); }
            finally { Interlocked.Exchange(ref _validating, 0); }
        }

        private void ValidateCore()
        {
            string token;
            StoredLogin stored;
            lock (_gate)
            {
                if (_current.State != LoginState.LoggedIn || string.IsNullOrEmpty(_token)) return;
                token = _token;
                stored = _stored?.Copy();
            }

            var now = _utcNow();
            if (stored != null && IsTooOld(stored, now))
            {
                Log.Info($"[Login] La sesión cumplió {MaxSessionAge.TotalDays:0} días (login {stored.LoggedInAtUtc:yyyy-MM-dd HH:mm} UTC): se pide login de nuevo.");
                EndSession(token, SessionTooOldMessage, deleteCredential: true);
                return;
            }

            // 1) Token por vencer o vencido: renovar antes de usarlo.
            if (stored != null && NeedsRefresh(stored, now))
            {
                var outcome = RefreshToken(token);
                if (outcome == RefreshOutcome.Lost) return;
                if (outcome == RefreshOutcome.Rejected)
                {
                    EndSession(token, RefreshRejectedMessage, deleteCredential: true);
                    return;
                }
                lock (_gate) { if (string.IsNullOrEmpty(_token)) return; token = _token; }
            }

            var r = _identity.GetUser(token);

            // 2) GitHub dice 401 aunque el token no debería haber vencido (reloj desfasado, sesión antigua): renovar y reintentar.
            if (r.Status == IdentityStatus.Unauthorized && _refresher != null)
            {
                Log.Warn($"[Login] {r.Detail} Token ...{TokenSuffix(token)}: se intenta renovar.");
                var outcome = RefreshToken(token);
                if (outcome == RefreshOutcome.Lost) return;
                if (outcome == RefreshOutcome.Renewed)
                {
                    lock (_gate) { if (string.IsNullOrEmpty(_token)) return; token = _token; }
                    r = _identity.GetUser(token);
                }
                else if (outcome == RefreshOutcome.Unavailable)
                {
                    Log.Info("[Login] No se pudo renovar ahora (sin conexión o GitHub no disponible); se mantiene la sesión guardada.");
                    return;
                }
            }

            switch (r.Status)
            {
                case IdentityStatus.Ok:
                    StoredLogin toSave = null;
                    bool wasValidated;
                    lock (_gate)
                    {
                        if (_token != token) return; // hubo logout o nuevo login mientras validaba
                        wasValidated = _current.ValidatedOnline;
                        bool changed = _current.Login != r.User.Login || _current.Name != r.User.Name
                                       || _current.AvatarUrl != r.User.AvatarUrl || _current.UserId != r.User.Id;
                        _current.Login = r.User.Login;
                        _current.Name = r.User.Name;
                        _current.AvatarUrl = r.User.AvatarUrl;
                        _current.UserId = r.User.Id;
                        _current.ValidatedOnline = true;
                        _current.LastFailure = null;
                        if (changed && _stored != null)
                        {
                            _stored.Login = r.User.Login;
                            _stored.Name = r.User.Name;
                            _stored.AvatarUrl = r.User.AvatarUrl;
                            _stored.UserId = r.User.Id;
                            toSave = _stored.Copy();
                        }
                    }
                    if (toSave != null) lock (_syncLock) TrySave(toSave);
                    // OnLoggedIn solo en la primera validación: la periódica (cada 30 min) no debe repetir el aviso.
                    if (!wasValidated) Log.Info($"[Login] Sesión de '{r.User.Login}' validada con GitHub.");
                    Raise(null, wasValidated ? (bool?)null : true);
                    break;

                case IdentityStatus.Unauthorized:
                    Log.Warn($"[Login] {r.Detail} Token ...{TokenSuffix(token)} rechazado y sin renovación posible: se pide login de nuevo.");
                    EndSession(token, "GitHub rechazó la sesión guardada (token revocado o vencido). Inicia sesión de nuevo.", deleteCredential: true);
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
            lock (_gate)
            {
                _pollCts?.Cancel();
                _pollCts = null;
                _periodic?.Dispose();
                _periodic = null;
                _storeSync?.Dispose();
                _storeSync = null;
            }
        }

        // ── renovación del token ─────────────────────────────────────────────

        private enum RefreshOutcome { Renewed, Rejected, Unavailable, Lost }

        private const string SessionTooOldMessage =
            "Pasaron 30 días desde tu inicio de sesión con GitHub. Inicia sesión de nuevo.";
        private const string RefreshRejectedMessage =
            "GitHub no aceptó renovar la sesión guardada. Inicia sesión de nuevo.";

        private static bool IsTooOld(StoredLogin s, DateTime now) =>
            s.LoggedInAtUtc.HasValue && now - s.LoggedInAtUtc.Value >= MaxSessionAge;

        private static bool NeedsRefresh(StoredLogin s, DateTime now) =>
            s.AccessExpiresAtUtc.HasValue && now >= s.AccessExpiresAtUtc.Value - RefreshMargin;

        /// <summary>
        /// Renueva el token bajo un bloqueo entre procesos. Antes de pedir uno nuevo relee la credencial: si otro
        /// GeneXus ya la renovó (o hubo un login nuevo), se adopta esa en vez de renovar otra vez (renovar
        /// invalida el token y el refresh anteriores).
        /// </summary>
        private RefreshOutcome RefreshToken(string expectedToken)
        {
            if (_refresher == null) return RefreshOutcome.Unavailable;

            using (_acquireRefreshLock())
            {
                StoredLogin mine;
                lock (_gate)
                {
                    if (_token != expectedToken) return RefreshOutcome.Lost;
                    mine = _stored?.Copy();
                }

                StoredLogin disk = null;
                try { disk = _store.Load(); }
                catch (Exception ex) { Log.Warn("[Login] No se pudo releer la sesión antes de renovar: " + ex.Message); }

                var now = _utcNow();
                if (disk != null && !string.IsNullOrEmpty(disk.Token) && disk.Token != expectedToken)
                {
                    if (!NeedsRefresh(disk, now) && !IsTooOld(disk, now))
                    {
                        Adopt(expectedToken, disk);
                        Log.Info($"[Login] Otra instancia ya renovó la sesión: se usa el token ...{TokenSuffix(disk.Token)} (vence {Fmt(disk.AccessExpiresAtUtc)}).");
                        return RefreshOutcome.Renewed;
                    }
                    mine = disk; // la guardada es más reciente: su refresh es el vigente
                }

                if (mine == null || string.IsNullOrEmpty(mine.RefreshToken))
                {
                    Log.Warn("[Login] El token venció y la sesión no tiene refresh token (sesión de una versión anterior): se pide login de nuevo.");
                    return RefreshOutcome.Rejected;
                }

                var res = _refresher.Refresh(mine.RefreshToken);
                switch (res.Status)
                {
                    case TokenRefreshStatus.Renewed:
                        var renewed = mine.Copy();
                        renewed.Token = res.Token.AccessToken;
                        // GitHub rota el refresh en cada uso; si no mandara uno nuevo se conserva el actual.
                        if (!string.IsNullOrEmpty(res.Token.RefreshToken)) renewed.RefreshToken = res.Token.RefreshToken;
                        renewed.AccessExpiresAtUtc = res.Token.AccessExpiresInSeconds > 0
                            ? now.AddSeconds(res.Token.AccessExpiresInSeconds) : (DateTime?)null;
                        lock (_syncLock)
                        {
                            TrySave(renewed);
                            Adopt(expectedToken, renewed);
                        }
                        Log.Info($"[Login] Sesión renovada con GitHub: token ...{TokenSuffix(renewed.Token)}, vence {Fmt(renewed.AccessExpiresAtUtc)}; "
                                 + $"login original {renewed.LoggedInAtUtc:yyyy-MM-dd HH:mm} UTC.");
                        return RefreshOutcome.Renewed;

                    case TokenRefreshStatus.Rejected:
                        Log.Warn("[Login] GitHub rechazó el refresh token: " + res.Detail);
                        return RefreshOutcome.Rejected;

                    default:
                        return RefreshOutcome.Unavailable;
                }
            }
        }

        private void Adopt(string expectedToken, StoredLogin s)
        {
            lock (_gate)
            {
                if (_token != expectedToken) return;
                _token = s.Token;
                _stored = s.Copy();
            }
        }

        private void EndSession(string expectedToken, string message, bool deleteCredential)
        {
            LoginSnapshot snap;
            lock (_syncLock)
            {
                lock (_gate)
                {
                    if (_token != expectedToken) return;
                    _discardedToken = _token;
                    _token = null;
                    _stored = null;
                    _current = new LoginSnapshot { State = LoginState.NotLoggedIn, LastFailure = message };
                    snap = Clone(_current);
                }
                if (deleteCredential) TryDelete();
            }
            Raise(snap, false);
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
                        CompleteLogin(r, cts);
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

        private void CompleteLogin(DevicePollResult poll, CancellationTokenSource cts)
        {
            var token = poll.AccessToken;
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

            var now = _utcNow();
            var stored = new StoredLogin
            {
                Token = token,
                Login = id.User.Login,
                Name = id.User.Name,
                AvatarUrl = id.User.AvatarUrl,
                UserId = id.User.Id,
                RefreshToken = poll.RefreshToken,
                AccessExpiresAtUtc = poll.AccessExpiresInSeconds > 0 ? now.AddSeconds(poll.AccessExpiresInSeconds) : (DateTime?)null,
                LoggedInAtUtc = now
            };

            LoginSnapshot snap;
            lock (_syncLock)
            {
                lock (_gate)
                {
                    if (!ReferenceEquals(_pollCts, cts)) return; // logout durante el último paso
                    _token = token;
                    _stored = stored.Copy();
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
                TrySave(stored);
            }
            Log.Info($"[Login] Sesión iniciada como '{id.User.Login}' (token ...{TokenSuffix(token)}, vence {Fmt(stored.AccessExpiresAtUtc)}, "
                     + $"refresh={(string.IsNullOrEmpty(stored.RefreshToken) ? "no" : "sí")}; se pedirá login de nuevo el {now.Add(MaxSessionAge):yyyy-MM-dd HH:mm} UTC).");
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

        private static string Fmt(DateTime? utc) =>
            utc.HasValue ? utc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "(sin vencimiento)";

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

        private void TryDelete()
        {
            try { _store.Delete(); }
            catch (Exception ex) { Log.Warn("[Login] No se pudo borrar la credencial guardada: " + ex.Message); }
        }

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
