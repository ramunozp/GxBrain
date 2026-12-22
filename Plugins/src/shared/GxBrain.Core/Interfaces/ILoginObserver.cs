using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    /// <summary>
    /// Punto de extensión del login: quien lo implemente se entera cuando el usuario inicia o cierra sesión
    /// (p. ej. el registro "Usado por"). OnLoggedIn se llama al iniciar sesión y también cada vez que la sesión
    /// guardada se valida con GitHub. Las implementaciones no deben bloquear.
    /// </summary>
    public interface ILoginObserver
    {
        void OnLoggedIn(LoginSnapshot snapshot);
        void OnLoggedOut(LoginSnapshot snapshot);
    }
}
