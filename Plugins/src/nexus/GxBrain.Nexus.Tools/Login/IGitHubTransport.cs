using System;
using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>Respuesta HTTP mínima (código + cuerpo).</summary>
    public sealed class GitHubHttpResult
    {
        public int StatusCode { get; set; }
        public string Body { get; set; }
        /// <summary>Cabecera X-GitHub-Request-Id (para cruzar un rechazo con el soporte/registro de GitHub). Puede ser null.</summary>
        public string RequestId { get; set; }
    }

    /// <summary>Falla de conectividad (sin internet, DNS, timeout, TLS). No es una respuesta HTTP de GitHub.</summary>
    public sealed class GitHubNetworkException : Exception
    {
        public GitHubNetworkException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>Transporte HTTP hacia GitHub; abstraído para poder probar el login sin red.</summary>
    public interface IGitHubTransport
    {
        /// <summary>POST application/x-www-form-urlencoded con Accept: application/json.</summary>
        /// <exception cref="GitHubNetworkException">Sin conectividad.</exception>
        GitHubHttpResult PostForm(string url, IDictionary<string, string> form);

        /// <summary>GET con Authorization: Bearer.</summary>
        /// <exception cref="GitHubNetworkException">Sin conectividad.</exception>
        GitHubHttpResult GetWithBearer(string url, string bearerToken);
    }
}
