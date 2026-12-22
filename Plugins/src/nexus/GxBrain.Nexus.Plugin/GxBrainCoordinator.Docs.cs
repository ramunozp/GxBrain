using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GxBrain.Core.Models;
using GxBrain.Core.Localization;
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
        private static string DetectDocsRequest(string prompt)
        {
            if (string.IsNullOrWhiteSpace(prompt)) return null;
            var p = prompt.Trim();

            string view = null;
            var m = System.Text.RegularExpressions.Regex.Match(p,
                @"^/docs\b\s*(funcional|tecnico|técnico|ambos)?",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success)
            {
                view = m.Groups[1].Success ? m.Groups[1].Value.ToLowerInvariant() : "ambos";
            }
            else if (System.Text.RegularExpressions.Regex.IsMatch(p,
                         @"\b(documentar|documentá|documenta|documentaci[oó]n|reporte[s]?\s+(funcional|t[eé]cnico))\b",
                         System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                     && System.Text.RegularExpressions.Regex.IsMatch(p,
                         @"\b(kb|knowledge\s*base|base\s+de\s+conocimiento|funcional|t[eé]cnic)\w*",
                         System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                bool f = System.Text.RegularExpressions.Regex.IsMatch(p, @"\bfuncional\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                bool t = System.Text.RegularExpressions.Regex.IsMatch(p, @"\bt[eé]cnic",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                view = f && !t ? "funcional" : t && !f ? "tecnico" : "ambos";
            }
            return view == "técnico" ? "tecnico" : view;
        }

        // Arma el JSON que el chat usa para mostrar la tarjeta de selección de secciones antes de
        // arrancar — el picker le pega a Documentation.DocumentationPipeline.SectionInfo(vista),
        // no a una lista hardcodeada aquí, así nunca queda desactualizado si cambian las secciones.
        // Cada ítem trae título + descripción (qué información va a traer esa sección), para que
        // el usuario elija con criterio y no a ciegas por el nombre solo.
        private static string BuildDocsPickerJson(string view)
        {
            var jo = new JObject { ["view"] = view };
            if (view == "funcional" || view == "ambos")
                jo["funcional"] = new JArray(Documentation.DocumentationPipeline.SectionInfo("funcional")
                    .Select(t => new JObject { ["title"] = t.Title, ["description"] = t.Description }));
            if (view == "tecnico" || view == "ambos")
                jo["tecnico"] = new JArray(Documentation.DocumentationPipeline.SectionInfo("tecnico")
                    .Select(t => new JObject
                    {
                        ["title"] = t.Title,
                        ["description"] = t.Description,
                        ["checked"] = t.Title != Documentation.DocumentationPipeline.GamSectionTitle
                    }));
            return jo.ToString(Formatting.None);
        }

        // El usuario confirmó la tarjeta de secciones (botón "Generar reporte") — arranca el
        // pipeline con SOLO esas secciones. Listas vacías/null por vista = no tocar esa vista.
        private string ConfirmDocsSections(string view, List<string> selFuncional, List<string> selTecnico,
            bool sketch = false, bool animate = true, bool shadow = false)
        {
            Dictionary<string, HashSet<string>> selected = null;
            if (selFuncional != null || selTecnico != null)
            {
                selected = new Dictionary<string, HashSet<string>>();
                if (selFuncional != null) selected["funcional"] = new HashSet<string>(selFuncional);
                if (selTecnico   != null) selected["tecnico"]   = new HashSet<string>(selTecnico);
            }
            return StartDocumentationPipeline(view, selected, sketch, animate, shadow);
        }

        // Arranca el pipeline en background y devuelve el texto de estado (para el Chat y el Terminal).
        // selectedTitles: null = todas las secciones de la(s) vista(s) pedida(s) (comportamiento
        // previo, el que usa el Terminal/MCP); no-null = solo las tildadas en la tarjeta del chat.
        // sketch: estilo de renderizado D2 elegido en la tarjeta (false = SVG normal, true = dibujado a mano).
        // animate: true (default) = líneas animadas en Flujos de trabajo/Arquitectura y dependencias;
        // false = mismas secciones pero con líneas fijas (pedido explícito 2026-07-16).
        // shadow: false (default) = sin sombra; true = sombra en todas las figuras de todos los diagramas.
        private string StartDocumentationPipeline(string view,
            IReadOnlyDictionary<string, HashSet<string>> selectedTitles = null, bool sketch = false,
            bool animate = true, bool shadow = false)
        {
            if (!IsSessionAllowed())
            {
                Log.Warn("[Login] Documentación bloqueada: no hay sesión de GitHub.");
                return LoginRequiredChatMessage();
            }
            EnsureSettings();
            if (_llmClient == null)
                return Msg.AiEngineNotReadyYet(_language);
            if (_docsRunning)
                return Msg.DocsAlreadyRunning(_language);

            _docsRunning = true;
            var v = view;
            // Mismo criterio que el chat normal (ver línea ~1481): el timeout configurado por
            // el usuario en Ajustes, no el default de 300s de la clase del cliente HTTP.
            int chatTimeoutSeconds = (_gxSettings != null && _gxSettings.ChatTimeoutSeconds > 0)
                ? _gxSettings.ChatTimeoutSeconds : 300;
            // Lista de exclusión propia del usuario (Ajustes ⚙, además de GAM/Control/
            // Logs_Save/Logs_Session que siempre se excluyen sin necesidad de configurarlos).
            var excludedObjectNames = (_gxSettings?.DocsExcludedObjects ?? "")
                .Split(',').Select(n => n.Trim()).Where(n => n.Length > 0).ToList();
            Task.Run(() =>
            {
                try
                {
                    var pipeline = new Documentation.DocumentationPipeline(
                        _llmClient, _session, _model, _chatSessionId,
                        msg => PostPhaseResult(BuildPanelJson(msg, 0, 0, 0m)),
                        (n, total, text) => PostPhaseThinking(n, total, text),
                        chatTimeoutSeconds, excludedObjectNames, sketch, animate, shadow, _language, IsSessionAllowed);
                    pipeline.Run(v, selectedTitles);
                }
                catch (Exception ex)
                {
                    Log.Error("[GxBrain] DocumentationPipeline falló.", ex);
                    PostPhaseResult(BuildPanelJson(Msg.DocsFailed(_language, ex.Message), 0, 0, 0m));
                }
                finally { _docsRunning = false; }
            });

            return Msg.DocsGenerating(_language, v);
        }

        // Entrada desde el Terminal (tool MCP generate_kb_report). argsJson: {"view":"...","sketch":bool,"animate":bool,"shadow":bool}
        private string RunDocsPipelineForTerminal(string argsJson)
        {
            try
            {
                string view = "ambos";
                bool sketch = false;
                bool animate = true;
                bool shadow = false;
                if (!string.IsNullOrWhiteSpace(argsJson))
                {
                    var jo = JObject.Parse(argsJson);
                    var vRaw = ((string)jo["view"] ?? "ambos").Trim().ToLowerInvariant();
                    if (vRaw == "funcional" || vRaw == "tecnico" || vRaw == "técnico" || vRaw == "ambos")
                        view = vRaw == "técnico" ? "tecnico" : vRaw;
                    sketch = (bool?)jo["sketch"] ?? false;
                    animate = (bool?)jo["animate"] ?? true;
                    shadow = (bool?)jo["shadow"] ?? false;
                }
                return StartDocumentationPipeline(view, null, sketch, animate, shadow);
            }
            catch (Exception ex)
            {
                Log.Error("[GxBrain] RunDocsPipelineForTerminal falló.", ex);
                return Msg.DocsStartFailed(_language, ex.Message);
            }
        }

        private string ComputeKnowledgePath()
        {
            try
            {
                var gxDir = GeneXusLocator.FindProgramDir();
                if (string.IsNullOrEmpty(gxDir)) return null;

                var path = Path.Combine(gxDir, "Packages", "GxBrain");
                if (Directory.Exists(path)) return path;

                path = Path.Combine(gxDir, "Addins", "GxBrain");
                if (Directory.Exists(path)) return path;

                path = Path.Combine(gxDir, "ExternalObjects", "GxBrain");
                if (Directory.Exists(path)) return path;

                Log.Warn($"[GxBrain] Knowledge no encontrado en Packages/GxBrain, Addins/GxBrain ni ExternalObjects/GxBrain.");
                return null;
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBrain] ComputeKnowledgePath: " + ex.Message);
                return null;
            }
        }

    }
}
