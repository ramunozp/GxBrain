using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Nexus.Tools.Tools.Documentation;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Plugin.Documentation
{
    // Extracción y filtrado de datos de la KB para el pipeline — ver DocumentationPipeline.cs para
    // la ejecución y DocumentationPipeline.Sections.cs para la definición de secciones.
    public sealed partial class DocumentationPipeline
    {
        private JObject _payloadCache;

        private JObject GetPayload()
        {
            if (_payloadCache != null) return _payloadCache;   // una extracción para ambas vistas
            try
            {
                var result = new GenerateKbDocumentationTool().Execute(_session,
                    new Dictionary<string, object>
                    {
                        ["scope"] = "full_kb",
                        ["maxObjects"] = int.MaxValue
                    });
                if (result == null || !result.Success || result.Data == null) return null;
                _payloadCache = JObject.FromObject(result.Data);
                return _payloadCache;
            }
            catch (Exception ex)
            {
                Log.Error("[Docs] GetPayload falló.", ex);
                return null;
            }
        }

        private static JArray UserObjects(JObject jo) =>
            jo["userObjects"] as JArray ?? new JArray();

        /// <summary>
        /// Agrupa userObjects por MÓDULO (no por objeto individual) — acotado por cantidad de
        /// módulos de la KB, que es chica y estable (decenas, no miles), a diferencia de la
        /// cantidad de objetos (que sí puede ser enorme). Se usa para las secciones de síntesis
        /// global (Resumen ejecutivo, Ficha técnica): necesitan ver la solución COMPLETA de una
        /// mirada sin que el prompt crezca con la cantidad de objetos de la KB.
        /// </summary>
        // Agrupa por (módulo, tipo) y no solo por módulo: si TODA la KB vive en un único módulo
        // (o cae en "(sin módulo)"), agrupar solo por módulo daría UN grupo gigante representado
        // por apenas 5 descripciones de muestra — un resumen ejecutivo pobre y no representativo
        // de millones de objetos, aunque el prompt no reviente por tamaño. GeneXus tiene un
        // puñado fijo de tipos de objeto (~50: Transaction, Procedure, WebPanel...), así que
        // partir también por tipo da grupos más chicos y representativos sin volver a depender
        // de la cantidad de objetos (sigue acotado por módulos × tipos, nunca por objetos).
        private static JArray ModuleGroups(JObject jo) =>
            new JArray(UserObjects(jo)
                .GroupBy(o => ((string)o["module"] ?? "(sin módulo)", (string)o["type"] ?? "(sin tipo)"))
                .Select(g => new JObject
                {
                    ["module"] = g.Key.Item1,
                    ["type"] = g.Key.Item2,
                    ["objectCount"] = g.Count(),
                    ["sampleDescriptions"] = new JArray(g.Select(o => (string)o["description"])
                        .Where(d => !string.IsNullOrWhiteSpace(d)).Distinct().Take(5))
                }));

        /// <summary>
        /// Recorta cada objeto a los campos que la sección necesita (sin trocear todavía).
        /// excludedObjectNames != null → sección de NEGOCIO del funcional: filtra ANTES de
        /// recortar campos (necesita "module", que varias secciones ni siquiera piden entre sus
        /// `fields`) vía IsAlwaysExcludedFromFuncional. null → sección técnica, sin filtrar.
        /// </summary>
        private static JArray SlimObjects(JObject jo, string[] fields, HashSet<string> excludedObjectNames = null)
        {
            var objs = UserObjects(jo).Cast<JObject>().AsEnumerable();
            if (excludedObjectNames != null)
                objs = objs.Where(o => !IsAlwaysExcludedFromFuncional(o, excludedObjectNames));
            return new JArray(objs.Select(o =>
            {
                var slim = new JObject();
                foreach (var f in fields)
                {
                    var v = o[f];
                    if (v != null && v.Type != JTokenType.Null) slim[f] = v;
                }
                return slim;
            }));
        }

        // GAM (GeneXus Access Manager) es infraestructura de seguridad, no negocio — el reporte
        // FUNCIONAL no debe detallar su lógica interna (no es lo que el usuario de negocio necesita
        // entender), a lo sumo mencionar que existe un paso de autenticación cuando otro objeto de
        // negocio real lo referencia. En KBs donde el cliente escribió sus propios wrappers de GAM
        // directamente en el Root Module (ej. GAMExampleLogin, GAM_BuildAppURL), el filtro por
        // módulo (userObjects vs frameworkUsed) no los separa — quedan mezclados con objetos de
        // negocio reales y generan diagramas de secuencia/reglas tan detallados como cualquier
        // Transaction real (bug reportado 2026-07-14, KB HubContable2: sección 'Flujos de trabajo'
        // con el detalle interno completo de GAMRoleSelect, GAMApplicationEntry, etc.). Se filtran
        // por NOMBRE (contiene 'GAM' en cualquier posición) solo en las secciones de NEGOCIO del
        // reporte funcional — el reporte técnico sigue viendo todo, ahí sí importa el detalle de
        // seguridad. Si la KB no usa GAM, este filtro no encuentra nada que sacar.
        private static bool IsGamRelated(string name) =>
            !string.IsNullOrEmpty(name) && name.IndexOf("GAM", StringComparison.OrdinalIgnoreCase) >= 0;

        // Regla ampliada del mismo día (pedido explícito 2026-07-14, KB HubContable2): además de
        // GAM, el reporte funcional excluye SIEMPRE cualquier objeto del módulo "Control" y
        // cualquier objeto cuyo nombre contenga "Logs_Save" o "Logs_Session" (logging técnico,
        // no negocio) — más la lista que el usuario tipeó en Ajustes ⚙ (match exacto de nombre,
        // no substring, a diferencia de GAM/Logs).
        private static bool IsAlwaysExcludedFromFuncional(JObject o, HashSet<string> customExcludedNames)
        {
            if (o == null) return false;
            var name = (string)o["name"];
            var module = (string)o["module"];

            if (IsGamRelated(name)) return true;
            if (!string.IsNullOrEmpty(module) &&
                string.Equals(module.Trim(), "Control", StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(name) &&
                (name.IndexOf("Logs_Save", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 name.IndexOf("Logs_Session", StringComparison.OrdinalIgnoreCase) >= 0)) return true;
            if (!string.IsNullOrEmpty(name) && customExcludedNames != null &&
                customExcludedNames.Contains(name)) return true;

            return false;
        }

        // Filtro profundo para el TÉCNICO cuando el usuario destildó 'Seguridad y despliegue
        // (GAM)' en el picker: a diferencia de ExcludeGam (que solo opera sobre una lista plana
        // de objetos "name"), aquí GAM puede aparecer en cualquier nivel — un string suelto
        // (metrics.orphans, sinDescription son List<string>) o un objeto con campo "name"
        // (mostReferenced, mostDependencies, recentActivity, complexitySummary). Sin este filtro
        // profundo, destildar la sección de seguridad solo la omitía a ELLA, pero GAM seguía
        // apareciendo en Arquitectura/dependencias, Calidad del modelo y Actividad reciente (bug
        // reportado 2026-07-14, KB HubContable2). Recorre arrays y objetos recursivamente.
        private static JToken StripGam(JToken token)
        {
            if (token is JArray arr)
            {
                var kept = new JArray();
                foreach (var item in arr)
                {
                    if (item.Type == JTokenType.String && IsGamRelated((string)item)) continue;
                    if (item is JObject asObj && IsGamRelated((string)asObj["name"])) continue;
                    kept.Add(StripGam(item));
                }
                return kept;
            }
            if (token is JObject obj)
            {
                var result = new JObject();
                foreach (var prop in obj.Properties())
                    result[prop.Name] = StripGam(prop.Value);
                return result;
            }
            return token;
        }

        /// <summary>Campos de resumen (chicos, no crecen con la cantidad de objetos de la KB).</summary>
        private static JObject SummaryExtras(JObject jo, string[] extraTopLevel = null)
        {
            var root = new JObject
            {
                ["totalObjects"]      = jo["totalObjects"],
                ["excludedInstalled"] = jo["excludedInstalled"],
                ["frameworkUsed"]     = new JArray(
                    (jo["frameworkUsed"] as JArray ?? new JArray())
                    .Select(f => (string)f["name"]).Where(n => n != null))
            };
            if (extraTopLevel != null)
                foreach (var key in extraTopLevel)
                    if (jo[key] != null) root[key] = jo[key];
            return root;
        }

        private void SaveChunk(string vista, string markdown, bool createNew, bool isFinal, int totalSteps)
        {
            try
            {
                // Pedido explícito 2026-07-16: más detalle en el TEXTO que acompaña la barra de
                // progreso (no tocar la barra en sí) durante el paso final (isFinal=true), que es
                // donde corre la reparación de diagramas D2 — antes esa etapa no mostraba nada,
                // el usuario solo veía el último "paso N/N" quieto durante mucho rato sin saber
                // qué estaba pasando. La barra queda clavada en N/N (ya es el último paso real);
                // solo cambia el texto.
                Action<string> onProgress = msg => _thinking(totalSteps, totalSteps, $"Reporte {vista} — {msg}");
                var result = new SaveKbDocumentationTool(_llm, _model, _sketch, _shadow, _runFolder, onProgress)
                    .Execute(_session,
                    new Dictionary<string, object>
                    {
                        ["reportType"] = vista == "funcional" ? "funcional" : "tecnico",
                        ["markdown"]   = markdown,
                        ["mode"]       = createNew ? "create" : "append",
                        ["isFinal"]    = isFinal
                    });
                if (result == null || !result.Success)
                    Log.Warn($"[Docs] SaveChunk {vista} (final={isFinal}) falló: {result?.Error}");
            }
            catch (Exception ex)
            {
                Log.Error($"[Docs] SaveChunk {vista} falló.", ex);
            }
        }
    }
}
