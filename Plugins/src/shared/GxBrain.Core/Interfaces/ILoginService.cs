using System;
using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    /// <summary>
    /// Login obligatorio con cuenta de GitHub (device flow). El estado vive en el proceso del plugin y se
    /// comparte entre el chat de GeneXus y los clientes MCP (consola).
    /// </summary>
    public interface ILoginService
    {
        /// <summary>Estado actual (copia; nunca incluye el token).</summary>
        LoginSnapshot Current { get; }

        bool IsLoggedIn { get; }

        /// <summary>Se dispara en cada cambio de estado (inicio de código, sesión iniciada, cierre, falla).</summary>
        event Action<LoginSnapshot> StateChanged;

        /// <summary>
        /// Inicia el device flow si hace falta y devuelve el estado resultante. Si ya hay sesión la devuelve tal cual;
        /// si ya hay un código vigente lo reutiliza. El polling corre en segundo plano.
        /// </summary>
        LoginSnapshot StartLogin();

        /// <summary>Cierra la sesión: cancela el flujo en curso y borra la credencial guardada.</summary>
        void Logout();

        /// <summary>
        /// Confirma la sesión guardada contra GitHub. 401 = token revocado: se borra la credencial.
        /// Sin red conserva la sesión guardada.
        /// </summary>
        void ValidateNow();

        void AddObserver(ILoginObserver observer);
    }
}
