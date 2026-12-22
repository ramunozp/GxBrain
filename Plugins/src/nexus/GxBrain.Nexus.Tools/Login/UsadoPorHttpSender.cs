using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>POST al Worker "Usado por" con el token de GitHub del usuario. Devuelve el código HTTP.</summary>
    public static class UsadoPorHttpSender
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

        public static int Post(Uri url, string token)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { /* sin efecto si el runtime no lo permite */ }
            // Sin redirecciones: el token solo va a la URL configurada.
            using (var handler = new HttpClientHandler { AllowAutoRedirect = false })
            using (var http = new HttpClient(handler) { Timeout = Timeout })
            using (var request = new HttpRequestMessage(HttpMethod.Post, url))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.UserAgent.ParseAdd("GxBrain");
                using (var response = http.SendAsync(request).GetAwaiter().GetResult())
                    return (int)response.StatusCode;
            }
        }
    }
}
