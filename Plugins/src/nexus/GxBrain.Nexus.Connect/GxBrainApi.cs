using System;
using System.IO;
using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Connect
{
    /// <summary>Resultado de una llamada: código HTTP y cuerpo JSON (o el error de conexión).</summary>
    public sealed class ApiResult
    {
        public int Status { get; set; }
        public JObject Body { get; set; }
        public string Error { get; set; }
        public bool Ok => Status == 200 && Body != null;

        /// <summary>Mensaje de error legible: el "error" del servidor o el de conexión.</summary>
        public string Message => Body?["error"]?.ToString() ?? Error ?? $"HTTP {Status}";
    }

    /// <summary>Cliente de los endpoints de terminal del servidor de GxBrain (localhost:puerto).</summary>
    public sealed class GxBrainApi
    {
        private readonly string _baseUrl;
        // Desactivar solo lectura espera la respuesta del diálogo en GeneXus (hasta 2 minutos).
        private const int TimeoutMs = 150000;

        public GxBrainApi(string port) { _baseUrl = $"http://localhost:{port}"; }

        public ApiResult Get(string path) => Send("GET", path, null);
        public ApiResult Post(string path, JObject body) => Send("POST", path, body?.ToString() ?? "{}");

        private ApiResult Send(string method, string path, string body)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(_baseUrl + path);
                req.Method = method;
                req.Timeout = TimeoutMs;
                req.ReadWriteTimeout = TimeoutMs;
                req.Accept = "application/json";
                req.Proxy = null;   // localhost: sin proxy del sistema
                if (body != null)
                {
                    var bytes = Encoding.UTF8.GetBytes(body);
                    req.ContentType = "application/json; charset=utf-8";
                    req.ContentLength = bytes.Length;
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                }
                using (var resp = (HttpWebResponse)req.GetResponse())
                    return Read(resp);
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse errResp)
            {
                using (errResp) return Read(errResp);
            }
            catch (WebException ex)
            {
                return new ApiResult { Status = 0, Error = "No se pudo conectar con GxBrain (¿GeneXus está abierto con la KB?): " + ex.Message };
            }
            catch (Exception ex)
            {
                return new ApiResult { Status = 0, Error = ex.Message };
            }
        }

        private static ApiResult Read(HttpWebResponse resp)
        {
            string text;
            using (var sr = new StreamReader(resp.GetResponseStream() ?? Stream.Null, Encoding.UTF8))
                text = sr.ReadToEnd();
            JObject json = null;
            string error = null;
            try { if (!string.IsNullOrWhiteSpace(text)) json = JObject.Parse(text); }
            catch (Exception ex) { error = "Respuesta no válida: " + ex.Message; }
            return new ApiResult { Status = (int)resp.StatusCode, Body = json, Error = error };
        }
    }
}
