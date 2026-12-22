using System;
using System.Threading.Tasks;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>
    /// Registra al usuario en la lista pública "Usado por" cuando su sesión queda validada con GitHub.
    /// Corre en segundo plano, como máximo una vez al día por usuario; una falla nunca afecta al login.
    /// </summary>
    public sealed class UsadoPorNotifier : ILoginObserver
    {
        private static readonly GxLogger Log = GxLogger.For<UsadoPorNotifier>();

        private readonly Uri _url;
        private readonly Func<string> _token;
        private readonly UsadoPorStateFile _state;
        private readonly Func<Uri, string, int> _send;
        private readonly object _gate = new object();
        private Task _pending = Task.CompletedTask;

        public UsadoPorNotifier(string serviceUrl, Func<string> token, UsadoPorStateFile state, Func<Uri, string, int> send)
        {
            _token = token ?? throw new ArgumentNullException(nameof(token));
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _send = send ?? throw new ArgumentNullException(nameof(send));

            if (string.IsNullOrWhiteSpace(serviceUrl)) return;
            if (Uri.TryCreate(serviceUrl, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps)
                _url = url;
            else
                Log.Warn("[UsadoPor] La URL del servicio no es una URL https válida: registro desactivado.");
        }

        public void OnLoggedIn(LoginSnapshot snapshot)
        {
            if (_url == null || snapshot == null || !snapshot.ValidatedOnline || string.IsNullOrEmpty(snapshot.Login))
                return;
            var login = snapshot.Login;
            lock (_gate)
            {
                // Encadenado: dos avisos seguidos no envían dos veces.
                _pending = _pending.ContinueWith(_ => Send(login), TaskScheduler.Default);
            }
        }

        public void OnLoggedOut(LoginSnapshot snapshot) { }

        /// <summary>Espera los envíos en curso (para pruebas).</summary>
        public bool WaitForPending(int timeoutMs)
        {
            Task pending;
            lock (_gate) pending = _pending;
            return pending.Wait(timeoutMs);
        }

        private void Send(string login)
        {
            try
            {
                var today = DateTime.UtcNow.Date;
                if (_state.WasSent(login, today)) return;
                var token = _token();
                if (string.IsNullOrEmpty(token))
                {
                    Log.Warn("[UsadoPor] No hay credencial guardada: no se registra.");
                    return;
                }
                int status = _send(_url, token);
                if (status >= 200 && status < 300)
                {
                    _state.MarkSent(login, today);
                    Log.Info($"[UsadoPor] '{login}' registrado en la lista pública.");
                }
                else
                {
                    Log.Warn($"[UsadoPor] El servicio respondió {status}; se reintentará en el próximo inicio.");
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[UsadoPor] No se pudo registrar (se reintentará en el próximo inicio): " + ex.GetBaseException().Message);
            }
        }
    }
}
