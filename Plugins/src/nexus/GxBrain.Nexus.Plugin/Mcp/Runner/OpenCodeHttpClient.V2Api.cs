using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using GxBrain.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Mcp.Runner
{
    // Operaciones sobre la API HTTP 2.x de opencode (prefijo /api/). En 2.x no existe el POST
    // session/{id}/message bloqueante: el modelo se fija aparte, /prompt devuelve de inmediato el
    // mensaje del usuario y la respuesta se lee consultando GET /api/session/{id}/message hasta que
    // aparece un mensaje 'idle' posterior. Este archivo reconstruye el MISMO JSON de respuesta que
    // esperaba ParseResponse ({info:{finish,tokens,cost}, parts:[{type:text}]}).
    public sealed partial class OpenCodeHttpClient
    {
        private string ApiUrl(string path) => $"{_serve.ServeUrl.TrimEnd('/')}/api/{path}";

        // En 2.x el modelo es estado de la sesión; el id del modelo va en 'id' (no 'modelID').
        private void SetSessionModel(string opencodeSessionId, string model, CancellationToken token, int? timeoutSec)
        {
            var (providerID, modelID) = SplitModel(model);
            var body = new JObject
            {
                ["model"] = new JObject { ["id"] = modelID, ["providerID"] = providerID }
            };
            PostJson(ApiUrl($"session/{opencodeSessionId}/model"), body.ToString(Formatting.None), token,
                timeoutSecondsOverride: timeoutSec);
        }

        private void SetSessionAgent(string opencodeSessionId, string agent, CancellationToken token, int? timeoutSec)
        {
            if (string.IsNullOrWhiteSpace(agent)) return;
            var body = new JObject { ["agent"] = agent };
            PostJson(ApiUrl($"session/{opencodeSessionId}/agent"), body.ToString(Formatting.None), token,
                timeoutSecondsOverride: timeoutSec);
        }

        // Contexto silencioso: /synthetic con resume=false deja el mensaje en la sesión sin disparar
        // respuesta del modelo (verificado contra opencode 2.4.2; con resume por defecto SÍ responde).
        private void PostSynthetic(string opencodeSessionId, string text, CancellationToken token, int? timeoutSec)
        {
            var body = new JObject { ["text"] = text, ["resume"] = false };
            PostJson(ApiUrl($"session/{opencodeSessionId}/synthetic"), body.ToString(Formatting.None), token,
                timeoutSecondsOverride: timeoutSec);
        }

        // Envía el prompt y espera la respuesta completa. Devuelve JSON compatible con ParseResponse.
        private string PromptAndWait(string opencodeSessionId, string text, CancellationToken token,
            int? timeoutSecondsOverride, string tag)
        {
            var promptUrl = ApiUrl($"session/{opencodeSessionId}/prompt");
            var body = new JObject { ["text"] = text, ["resume"] = true };
            var ack = PostJson(promptUrl, body.ToString(Formatting.None), token, tag, timeoutSecondsOverride);
            var userMsgId = JObject.Parse(ack)["data"]?["id"]?.ToString();
            if (string.IsNullOrEmpty(userMsgId))
                throw new InvalidOperationException($"opencode no retornó id de mensaje en POST {promptUrl}. Respuesta: {ack}");

            int timeoutSec = (timeoutSecondsOverride ?? TimeoutSeconds) > 0 ? (timeoutSecondsOverride ?? TimeoutSeconds) : 120;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int delayMs = 400;
            var listUrl = ApiUrl($"session/{opencodeSessionId}/message?order=desc&limit=100");

            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (sw.Elapsed.TotalSeconds >= timeoutSec)
                {
                    Task_Interrupt(opencodeSessionId);
                    var tex = new TimeoutException($"El modelo no respondió en {timeoutSec}s. Propósito={tag}.");
                    tex.Data["TimeoutSeconds"] = timeoutSec;
                    tex.Data["Purpose"] = tag;
                    throw tex;
                }

                var json = GetJson(listUrl);
                var result = TryBuildResponse(JObject.Parse(json), userMsgId);
                if (result != null) return result;

                if (token.WaitHandle.WaitOne(delayMs))
                    token.ThrowIfCancellationRequested();
                delayMs = Math.Min((int)(delayMs * 1.5), 2000);
            }
        }

        // Recorre los mensajes (más nuevo primero) hasta el del usuario. Devuelve null si aún no hay 'idle'.
        private static string TryBuildResponse(JObject list, string userMsgId)
        {
            var data = list["data"] as JArray ?? new JArray();
            var assistants = new List<JToken>();
            JToken idle = null;
            bool foundUser = false;
            foreach (var m in data)
            {
                var type = m["type"]?.ToString();
                if (m["id"]?.ToString() == userMsgId) { foundUser = true; break; }
                if (type == "idle" && idle == null) idle = m;
                else if (type == "assistant") assistants.Insert(0, m);
            }
            if (!foundUser || idle == null) return null;

            var outcome = idle["outcome"]?.ToString();
            if (outcome == "failed")
            {
                JToken err = idle["error"];
                if (err == null && assistants.Count > 0)
                    err = assistants[assistants.Count - 1]["error"] ?? assistants[assistants.Count - 1]["retry"]?["error"];
                throw new InvalidOperationException("opencode: el turno falló. " + (err?.ToString(Formatting.None) ?? "(sin detalle)"));
            }
            if (outcome == "interrupted")
                throw new InvalidOperationException("opencode: el turno fue interrumpido.");

            var text = new StringBuilder();
            long tin = 0, tout = 0; decimal cost = 0m; string finish = null;
            foreach (var a in assistants)
            {
                foreach (var c in a["content"] as JArray ?? new JArray())
                    if (c["type"]?.ToString() == "text") text.Append(c["text"]?.ToString());
                tin  += a["tokens"]?["input"]?.Value<long?>() ?? 0;
                tout += a["tokens"]?["output"]?.Value<long?>() ?? 0;
                cost += a["cost"]?.Value<decimal?>() ?? 0m;
                finish = a["finish"]?.ToString() ?? finish;
            }
            var res = new JObject
            {
                ["info"]  = new JObject { ["finish"] = finish ?? "stop", ["cost"] = cost,
                                          ["tokens"] = new JObject { ["input"] = tin, ["output"] = tout } },
                ["parts"] = new JArray { new JObject { ["type"] = "text", ["text"] = text.ToString() } }
            };
            return res.ToString(Formatting.None);
        }

        private void Task_Interrupt(string opencodeSessionId)
        {
            try { PostJson(ApiUrl($"session/{opencodeSessionId}/interrupt"), "{}", CancellationToken.None, timeoutSecondsOverride: 5); }
            catch (Exception ex) { Log.Warn($"[HttpClient] interrupt tras timeout falló: {ex.Message}"); }
        }
    }
}
