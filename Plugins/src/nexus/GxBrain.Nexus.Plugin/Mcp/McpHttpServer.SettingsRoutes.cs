using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using GxBrain.Core.Validation;
using GxBrain.Nexus.Plugin.Mcp.Settings;
using GxBrain.Nexus.Tools.Tools.LoginTools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp
{
    // Endpoints REST para la terminal (GxBrain.Connect): configuración y login con GitHub.
    //   GET  /settings       configuración actual, opciones válidas y estado de la sesión (sin login)
    //   POST /settings       cambia opciones (exige sesión de GitHub)
    //   POST /login          inicia el login (device flow) o devuelve el usuario si ya hay sesión
    //   GET  /login/status   estado del login
    //   POST /logout         cierra la sesión
    public partial class McpHttpServer
    {
        private ITerminalSettingsHandler _settingsHandler;

        /// <summary>Habilita GET/POST /settings. Sin handler responden 404 (servidores de agente).</summary>
        public void SetSettingsHandler(ITerminalSettingsHandler handler) => _settingsHandler = handler;

        /// <summary>true si la petición era de estos endpoints y ya se respondió.</summary>
        private bool TryHandleTerminalRoute(HttpListenerContext ctx, string method, string path)
        {
            bool isGet = method == "GET", isPost = method == "POST";
            if (_agentContext != null) return false;   // los servidores de agente no exponen esto

            if (string.Equals(path, "/settings", StringComparison.OrdinalIgnoreCase) && (isGet || isPost))
            {
                if (_settingsHandler == null) { WriteJson(ctx, 404, Err("Configuración por terminal no disponible.")); return true; }
                if (isGet) { Respond(ctx, SafeCall(() => _settingsHandler.GetSettings())); return true; }

                if (!LoginGuard.IsAllowed(_loginService))
                {
                    Log.Warn("[Settings] POST /settings bloqueado: no hay sesión de GitHub.");
                    WriteJson(ctx, 401, Err("Cambiar la configuración requiere iniciar sesión con GitHub: .\\gxbrain.cmd login en PowerShell (gxbrain login en cmd), desde la carpeta web de la KB"));
                    return true;
                }
                JObject changes;
                try { changes = JObject.Parse(ReadBody(ctx) is string b && b.Trim().Length > 0 ? b : "{}"); }
                catch (Exception ex)
                {
                    Log.Warn("[Settings] POST /settings con JSON inválido: " + ex.Message);
                    WriteJson(ctx, 400, Err("JSON inválido: " + ex.Message));
                    return true;
                }
                Respond(ctx, SafeCall(() => _settingsHandler.UpdateSettings(changes)));
                return true;
            }

            if (string.Equals(path, "/update", StringComparison.OrdinalIgnoreCase) && (isGet || isPost))
            { HandleUpdateRoute(ctx, isGet); return true; }   // ver McpHttpServer.UpdateRoutes.cs

            if (string.Equals(path, "/login", StringComparison.OrdinalIgnoreCase) && isPost)
            { RespondTool(ctx, LoginToolNames.Login); return true; }
            if (string.Equals(path, "/login/status", StringComparison.OrdinalIgnoreCase) && isGet)
            { RespondTool(ctx, LoginToolNames.LoginStatus); return true; }
            if (string.Equals(path, "/logout", StringComparison.OrdinalIgnoreCase) && isPost)
            { RespondTool(ctx, LoginToolNames.Logout); return true; }

            return false;
        }

        private void RespondTool(HttpListenerContext ctx, string toolName)
        {
            try
            {
                var r = _tools.Invoke(toolName, new Dictionary<string, object>(), _session);
                if (r.Success) WriteJson(ctx, 200, JsonConvert.SerializeObject(r.Data));
                else WriteJson(ctx, 500, Err(r.Error));
            }
            catch (Exception ex)
            {
                Log.Error($"[Settings] {toolName} por terminal falló.", ex);
                WriteJson(ctx, 500, Err(ex.Message));
            }
        }

        private TerminalSettingsResponse SafeCall(Func<TerminalSettingsResponse> call)
        {
            try { return call() ?? TerminalSettingsResponse.Error(500, "Sin respuesta."); }
            catch (Exception ex)
            {
                Log.Error("[Settings] Error en endpoint de configuración.", ex);
                return TerminalSettingsResponse.Error(500, ex.Message);
            }
        }

        private static void Respond(HttpListenerContext ctx, TerminalSettingsResponse r)
            => WriteJson(ctx, r.StatusCode, JsonConvert.SerializeObject(r.Body));

        private static string ReadBody(HttpListenerContext ctx)
        {
            using (var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding ?? Encoding.UTF8))
                return sr.ReadToEnd();
        }

        private static string Err(string message) => JsonConvert.SerializeObject(new { error = message });
    }
}
