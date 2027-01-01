using System.Threading.Tasks;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>Arma el <see cref="LoginService"/> real (HTTP a GitHub + Credential Manager de Windows).</summary>
    public static class LoginServiceFactory
    {
        /// <summary>Client ID público de la OAuth App de GxBrain (device flow, sin client secret; no es secreto).</summary>
        public const string ClientId = "Ov23li6BrOoj1HsLD3rm";

        /// <summary>Cada cuánto se revalida (y renueva antes de vencer) la sesión con GeneXus abierto.</summary>
        public static readonly System.TimeSpan PeriodicValidation = System.TimeSpan.FromMinutes(30);

        /// <summary>Cada cuánto se relee la credencial guardada para reflejar un login/logout hecho en otra instancia.</summary>
        public static readonly System.TimeSpan StoreSync = System.TimeSpan.FromSeconds(5);

        /// <summary>
        /// Crea el servicio, carga la sesión guardada y la valida con GitHub en segundo plano y luego cada 30 min
        /// (renueva el token de 8 h con el refresh token; sin internet se conserva la guardada; a los 30 días
        /// desde el login se pide login de nuevo).
        /// </summary>
        public static LoginService CreateDefault()
        {
            var http = new HttpClientGitHubTransport();
            var store = new WindowsCredentialLoginStore();
            var service = new LoginService(
                store,
                new GitHubDeviceFlowClient(http, ClientId),
                new GitHubIdentityClient(http),
                refresher: new GitHubTokenRefresher(http, ClientId));
            // Antes de validar: el observador debe enterarse también de la sesión guardada.
            service.AddObserver(new UsadoPorNotifier(
                UsadoPorConfig.ServiceUrl,
                () => store.Load()?.Token,
                new UsadoPorStateFile(),
                UsadoPorHttpSender.Post));
            service.Initialize();
            Task.Run(() => service.ValidateNow());
            service.StartPeriodicValidation(PeriodicValidation);
            service.StartStoreSync(StoreSync);
            return service;
        }
    }
}
