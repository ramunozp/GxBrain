using System;
using System.Threading;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>
    /// Bloqueo entre procesos (mutex con nombre de la sesión de Windows). Evita que dos GeneXus abiertos renueven
    /// el token a la vez: cada renovación invalida el token y el refresh anteriores. Si no se obtiene a tiempo,
    /// se sigue sin bloqueo (se loguea): es preferible a dejar la sesión colgada.
    /// </summary>
    public sealed class NamedMutexLock : IDisposable
    {
        public const string RefreshMutexName = @"Local\GxBrain.GitHubLogin.Refresh";
        private static readonly GxLogger Log = GxLogger.For<NamedMutexLock>();

        private Mutex _mutex;
        private bool _owned;

        private NamedMutexLock() { }

        public static IDisposable Acquire(string name, TimeSpan timeout)
        {
            var l = new NamedMutexLock();
            try
            {
                l._mutex = new Mutex(false, name);
                try { l._owned = l._mutex.WaitOne(timeout); }
                catch (AbandonedMutexException ex)
                {
                    // Otro proceso terminó sin liberarlo: el mutex queda tomado por nosotros.
                    Log.Warn("[Login] Mutex de renovación abandonado por otro proceso; se toma igual: " + ex.Message);
                    l._owned = true;
                }
                if (!l._owned) Log.Warn($"[Login] No se obtuvo el bloqueo de renovación en {timeout.TotalSeconds}s; se sigue sin bloqueo.");
            }
            catch (Exception ex)
            {
                Log.Warn("[Login] No se pudo crear el bloqueo de renovación; se sigue sin bloqueo: " + ex.Message);
            }
            return l;
        }

        public void Dispose()
        {
            try
            {
                if (_owned) _mutex.ReleaseMutex();
            }
            catch (Exception ex)
            {
                Log.Warn("[Login] No se pudo liberar el bloqueo de renovación: " + ex.Message);
            }
            finally
            {
                _owned = false;
                _mutex?.Dispose();
                _mutex = null;
            }
        }
    }
}
