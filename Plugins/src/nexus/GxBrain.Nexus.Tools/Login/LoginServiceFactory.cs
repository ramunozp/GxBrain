using System.Threading.Tasks;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>Arma el <see cref="LoginService"/> real (HTTP a GitHub + Credential Manager de Windows).</summary>
    public static class LoginServiceFactory
    {
        /// <summary>Client ID público de la OAuth App de GxBrain (device flow, sin client secret; no es secreto).</summary>
        public const string ClientId = "Ov23li6BrOoj1HsLD3rm";

        /// <summary>
        /// Crea el servicio, carga la sesión guardada y la valida con GitHub en segundo plano
        /// (sin internet se conserva la guardada; un 401 la borra).
        /// </summary>
        public static LoginService CreateDefault()
        {
            var http = new HttpClientGitHubTransport();
            var store = new WindowsCredentialLoginStore();
            var service = new LoginService(
                store,
                new GitHubDeviceFlowClient(http, ClientId),
                new GitHubIdentityClient(http));
            // Antes de validar: el observador debe enterarse también de la sesión guardada.
            service.AddObserver(new UsadoPorNotifier(
                UsadoPorConfig.ServiceUrl,
                () => store.Load()?.Token,
                new UsadoPorStateFile(),
                UsadoPorHttpSender.Post));
            service.Initialize();
            Task.Run(() => service.ValidateNow());
            return service;
        }
    }
}
