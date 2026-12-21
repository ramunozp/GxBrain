using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Panel;
using GxBrain.Nexus.Tools.Context;
using GxBrain.Nexus.Tools.Infrastructure;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Cortex.Context;
using GxBrain.Nexus.Plugin.Mcp;
using GxBrain.Core.Tones;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Tools;
using GxBrain.Memory.SqlServer;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Nexus.Plugin.Mcp.Diff;
using GxBrain.Sentinel;
using GxBrain.Sentinel.Execution;
using Artech.Architecture.UI.Framework.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin
{
    public partial class GxBrainCoordinator
    {
        private bool PhaseObjectsExistInKb(System.Collections.Generic.List<string> objectNames)
        {
            if (objectNames == null || objectNames.Count == 0 || _toolsWrapper == null)
                return true;
            return CheckObjectsExistInKb(objectNames).Values.Any(v => v);
        }

        // Chequeo real contra la KB, un objeto a la vez, devuelto por nombre — a diferencia de
        // PhaseObjectsExistInKb (que solo dice "alguno existe") esto permite decirle al LLM,
        // objeto por objeto, cuál ya existe y cuál no ANTES de que arranque a trabajar la fase.
        // Bug real (log 2026-07-19): sin este dato verificado, el modelo especulaba por su cuenta
        // si los objetos existían o no (a veces inventando que había "revisado logs" de intentos
        // previos, cosa que no puede hacer), perdiendo varios minutos en eso antes de responder.
        private System.Collections.Generic.Dictionary<string, bool> CheckObjectsExistInKb(
            System.Collections.Generic.List<string> objectNames)
        {
            var resultMap = new System.Collections.Generic.Dictionary<string, bool>();
            if (objectNames == null || _toolsWrapper == null) return resultMap;
            foreach (var name in objectNames)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                try
                {
                    var result = _toolsWrapper.Invoke("check_object_exists",
                        new System.Collections.Generic.Dictionary<string, object> { { "objectName", name } }, _session);
                    bool exists = false;
                    if (result?.Success == true && result.Data != null)
                    {
                        var jObj = JObject.FromObject(result.Data);
                        exists = jObj.Value<bool?>("exists") == true;
                    }
                    resultMap[name] = exists;
                }
                catch (Exception ex) { Log.Warn($"[GxBrain/Phase] CheckObjectsExistInKb('{name}'): {ex.Message}"); }
            }
            return resultMap;
        }

        // Devuelve true si 'actions' toca (set_part_content, add_variable, etc.) un objeto que NO
        // existe en la KB y el plan no incluye el create_object correspondiente — un plan así no puede
        // funcionar y no debería llegar a mostrarse. Bug real, reproducido: la Fase 3/4 de P_FacturaLinea
        // devolvió solo set_part_content sobre un objeto inexistente; GxBrain lo validó igual (el DryRun
        // arma un objeto temporal propio para poder probar la sintaxis, así que "ejecutable=True" no
        // prueba que el PLAN REAL, tal cual viene, vaya a funcionar) y mostró un diff con "antes" vacío
        // sobre algo que nunca se creó.
        private bool PhaseActionsMissingCreate(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            if (actions == null || actions.Count == 0 || _toolsWrapper == null) return false;

            // create_object y restore_object "hacen existir" un objeto sin necesitar que ya esté en la
            // KB — cualquier otra acción del MISMO plan sobre ese nombre (ej. set_part_content para
            // reemplazar el código restaurado) tampoco debe rechazarse, aunque el objeto todavía no
            // exista al momento de este chequeo.
            var createdNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
                if ((string.Equals(a?.Tool, "create_object", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(a?.Tool, "restore_object", StringComparison.OrdinalIgnoreCase))
                    && a.Parameters != null && a.Parameters.TryGetValue("objectName", out var cn) && cn != null)
                    createdNames.Add(cn.ToString());

            foreach (var a in actions)
            {
                if (a?.Parameters == null) continue;
                if (string.Equals(a.Tool, "create_object", StringComparison.OrdinalIgnoreCase)) continue;
                // restore_object es la ÚNICA otra acción que legítimamente "hace existir" un objeto sin
                // create_object — por definición opera sobre un objeto que HOY no existe en la KB (fue
                // borrado). Sin esto, este mismo guardia (pensado para detectar un plan roto que modifica
                // algo sin crearlo) bloqueaba TODO restore, tanto en fases como en la aprobación normal
                // del chat — bug real, reproducido: "confirmé pero no restauró nada", sin ningún error
                // visible más allá de un mensaje genérico.
                if (string.Equals(a.Tool, "restore_object", StringComparison.OrdinalIgnoreCase)) continue;
                if (!a.Parameters.TryGetValue("objectName", out var on) || on == null) continue;
                var name = on.ToString();
                if (createdNames.Contains(name)) continue; // este mismo plan ya lo crea

                try
                {
                    var result = _toolsWrapper.Invoke("check_object_exists",
                        new System.Collections.Generic.Dictionary<string, object> { { "objectName", name } }, _session);
                    if (result?.Success == true && result.Data != null)
                    {
                        var jObj = JObject.FromObject(result.Data);
                        if (jObj.Value<bool?>("exists") != true)
                        {
                            Log.Warn($"[GxBrain/Phase] PhaseActionsMissingCreate: '{a.Tool}' sobre '{name}' — no existe y el plan no la crea.");
                            return true; // no existe y este plan no lo crea → plan inválido
                        }
                    }
                }
                catch (Exception ex) { Log.Warn($"[GxBrain/Phase] PhaseActionsMissingCreate('{name}'): {ex.Message}"); }
            }
            return false;
        }

        // Último recurso: si NINGUNA acción del plan trajo objectType para este objeto (canónico vacío),
        // se resuelve contra la KB real en vez de dejarlo vacío — un objectType vacío corriente abajo
        // rompe el agrupado/diff de cualquier código que compare tipos como string.
        private string ResolveObjectTypeIfEmpty(string objName, string objType,
            System.Collections.Generic.List<ToolCallEntry> objActions)
        {
            if (!string.IsNullOrEmpty(objType) || _toolsWrapper == null || string.IsNullOrEmpty(objName))
                return objType;
            Log.Info($"[GxBrain/Approve] ResolveObjectTypeIfEmpty: '{objName}' llegó sin objectType — resolviendo (camino de diff, no ejecución directa).");
            try
            {
                var result = _toolsWrapper.Invoke("check_object_exists",
                    new System.Collections.Generic.Dictionary<string, object> { { "objectName", objName } }, _session);
                if (result?.Success == true && result.Data != null)
                {
                    var jObj = JObject.FromObject(result.Data);
                    var resolved = jObj["objectType"]?.ToString();
                    if (!string.IsNullOrEmpty(resolved) && !string.Equals(resolved, "unknown", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var a in objActions)
                            if (a?.Parameters != null) a.Parameters["objectType"] = resolved;
                        return resolved;
                    }
                }
            }
            catch (Exception ex) { Log.Warn($"[GxBrain] ResolveObjectTypeIfEmpty('{objName}'): {ex.Message}"); }
            return objType;
        }

        private void TryOpenAffectedObjects(System.Collections.Generic.List<ToolCallEntry> actions)
        {
            if (_toolsWrapper == null) return;
            var alreadyOpened = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                if (a?.Parameters == null) continue;
                a.Parameters.TryGetValue("objectName", out var objNameObj);
                a.Parameters.TryGetValue("objectType", out var objTypeObj);
                var objName = objNameObj?.ToString();
                var objType = objTypeObj?.ToString();
                if (string.IsNullOrWhiteSpace(objName)) continue;
                var key = (objType ?? "") + "::" + objName;
                if (!alreadyOpened.Add(key)) continue;

                // Bug real, reproducido: si el editor de este objeto YA estaba abierto (ej. la pestaña de
                // Rules/Events), open_kb_objects (OpenDocument del SDK) solo le da foco — NO relee el
                // modelo tras el Save() que acaba de aplicar el plan. El usuario veía el contenido viejo
                // hasta cambiar de pestaña y volver (lo que sí dispara un refresh real en el IDE). Forzar
                // el reload EXPLÍCITO aquí, antes de reabrir, cubre ese caso sin tocar el flujo normal.
                try
                {
                    SuppressNextOnOpen(objType, objName);
                    var model = UIServices.KB?.CurrentKB?.DesignModel;
                    var kbObj = model?.Objects.GetAll().FirstOrDefault(o =>
                        string.Equals(o.Name, objName, StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrEmpty(objType) || string.Equals(o.TypeDescriptor?.Name, objType, StringComparison.OrdinalIgnoreCase)));
                    var docMgr = UIServices.DocumentManager;
                    if (kbObj != null && docMgr != null && docMgr.IsOpenDocument(kbObj))
                    {
                        docMgr.ReloadOpenObject(kbObj);
                        Log.Info($"[GxBrain] Editor abierto de '{objType}:{objName}' recargado tras aplicar el plan.");
                    }
                }
                catch (Exception ex) { Log.Warn($"[GxBrain] ReloadOpenObject('{objType}:{objName}') falló: {ex.Message}"); }

                try
                {
                    // Marcar ANTES de reabrir: esta reapertura es un refresco propio de GxBrain, no
                    // una apertura del usuario — sin esto, el AfterOpenDocument que dispara re-lanza
                    // on_open sobre el mismo objeto que recién se terminó de procesar (bug real,
                    // reproducido 2026-07-22: un agente on_open+write se auto-disparaba en bucle cada
                    // vez que escribía algo, compitiendo por el mismo proceso opencode consigo mismo).
                    SuppressNextOnOpen(objType, objName);
                    _toolsWrapper.Invoke("open_kb_objects", new System.Collections.Generic.Dictionary<string, object>
                    {
                        { "nameFilter", objName },
                        { "objectType", objType ?? string.Empty }
                    }, _session);
                    Log.Info($"[GxBrain] Abriendo objeto: {objType}:{objName}");
                }
                catch (Exception ex) { Log.Warn($"[GxBrain] No se pudo abrir '{objType}:{objName}': {ex.Message}"); }
            }
        }

        private static string ApproveJson(bool ok, string explanation)
        {
            return "{\"ok\":" + (ok ? "true" : "false") +
                   ",\"needsContinuation\":false,\"explanation\":\"" + JsonStr(explanation) + "\"}";
        }

        private static string JsonStr(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"")
                    .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        }

        private void BuildToolLists()
        {
            try
            {
                var reg = new ToolRegistry(_recycleBin, _memory);
                var all = reg.GetAll();
                _readTools  = all.Where(t => t.IsReadOnly).Select(t => t.Name).ToList();
                // suggest_code_hunks queda afuera del catálogo de chat a propósito: es exclusiva de
                // agentes de fondo (ver GxBrainCoordinator.Agents.cs, AgentWriteTools) — el chat ya
                // tiene su propio pipeline de diff/aprobación para ediciones reales, y esta tool
                // SIEMPRE deja el resultado comentado/inerte, lo cual confundiría a un pedido de chat
                // normal que espera un cambio activo.
                _writeTools = all.Where(t => !t.IsReadOnly
                    && !string.Equals(t.Name, "suggest_code_hunks", StringComparison.OrdinalIgnoreCase))
                    .Select(t => t.Name).ToList();
                Log.Info($"[GxBrain] Tools: {_readTools.Count} lectura, {_writeTools.Count} escritura.");
            }
            catch (Exception ex) { Log.Warn("[GxBrain] BuildToolLists: " + ex.Message); }
        }

        // ── Pipeline de documentación por secciones (Chat /docs + Terminal generate_kb_report) ──

        private volatile bool _docsRunning;

        // Devuelve la vista pedida ("funcional"|"tecnico"|"ambos") o null si el prompt no es un
        // pedido de documentación. /docs manda; la detección natural es deliberadamente
        // conservadora para no interceptar prompts que solo mencionan reportes.
    }
}
