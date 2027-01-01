using System;
using System.Net;
using System.Text.RegularExpressions;
using GxBrain.Core.Validation;
using GxBrain.Nexus.Plugin.Notices;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp
{
    // GET /update y POST /update {"skip":"x"} (para GxBrain.Connect) y aviso de versión nueva en get_context.
    public partial class McpHttpServer
    {
        private UpdateService _updates;

        /// <summary>Habilita /update y el aviso en get_context. Sin servicio responden 404 (servidores de agente).</summary>
        public void SetUpdateService(UpdateService updates) => _updates = updates;

        private void HandleUpdateRoute(HttpListenerContext ctx, bool isGet)
        {
            if (_updates == null) { WriteJson(ctx, 404, Err("Actualización no disponible.")); return; }
            try
            {
                if (isGet)
                {
                    // En un hilo del ThreadPool y sin contexto de sincronización: esperar aquí no bloquea la UI.
                    WriteJson(ctx, 200, JsonConvert.SerializeObject(_updates.GetAsync().GetAwaiter().GetResult()));
                    return;
                }

                if (!LoginGuard.IsAllowed(_loginService))
                {
                    Log.Warn("[Update] POST /update bloqueado: no hay sesión de GitHub.");
                    WriteJson(ctx, 401, Err("Omitir una versión requiere iniciar sesión con GitHub: .\\gxbrain.cmd login en PowerShell (gxbrain login en cmd), desde la carpeta web de la KB"));
                    return;
                }
                string version = null;
                try { version = (string)JObject.Parse(ReadBody(ctx))["skip"]; }
                catch (Exception ex) { Log.Warn("[Update] POST /update con JSON inválido: " + ex.Message); }
                if (version == null || !Regex.IsMatch(version, @"^\d+(\.\d+){1,3}$"))
                {
                    WriteJson(ctx, 400, Err("Se espera {\"skip\":\"<versión>\"}."));
                    return;
                }
                if (_updates.Skip(version)) WriteJson(ctx, 200, "{\"ok\":true}");
                else WriteJson(ctx, 500, Err("No se pudo guardar la versión omitida."));
            }
            catch (Exception ex)
            {
                Log.Error("[Update] Error en /update.", ex);
                WriteJson(ctx, 500, Err(ex.Message));
            }
        }

        /// <summary>Antepone el aviso de versión nueva, solo para clientes externos.</summary>
        private string WithUpdateNotice(string markdown, string callerOrigin)
        {
            if (_updates == null || !McpContextGate.IsExternal(_agentContext != null, callerOrigin)) return markdown;
            try
            {
                var notice = _updates.TakeContextNotice();
                return notice == null ? markdown : notice + "\n\n" + markdown;
            }
            catch (Exception ex) { Log.Warn("[Update] No se pudo añadir el aviso de versión nueva: " + ex.Message); return markdown; }
        }
    }
}
