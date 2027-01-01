using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Artech.Architecture.Common.Descriptors;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Services;
using Artech.Udm.Framework;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Extensions;

namespace GxBrain.Nexus.Tools.Tools.Xpz
{
    public class ExportObjectsXpzTool : KbToolBase
    {
        public override string Name => "export_objects_xpz";

        public override string Description =>
            "Exporta objetos de la KB a un archivo XPZ. " +
            "Modo 1: objectType+objectNames para un tipo ('*' exporta todos). " +
            "Modo 2: objectType='*' exporta todos los tipos. " +
            "Modo 3: objectSpecs='Nombre:Tipo,Nombre:Tipo' para tipos mezclados. " +
            "Con groupByType=true genera un XPZ separado por cada tipo. " +
            "Con excludeParts se excluyen Parts puntuales (SourcePart, RulesPart, EventsPart, VariablesPart, " +
            "WebFormPart) — se exporta una copia en memoria sin esas Parts, el objeto real de la KB no se " +
            "modifica. Solo aplica a los tipos que tienen esa Part (se ignora si no corresponde).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("filePath", "string",
                "Ruta absoluta del archivo .xpz a generar (ej: C:\\exports\\objetos.xpz)"),
            Optional("objectType", "string",
                "Tipo GeneXus ('Transaction', 'WebPanel', etc.) o '*' para todos los tipos. " +
                "Requerido si no se usa objectSpecs.", null),
            Optional("objectNames", "string",
                "Nombres separados por coma, o '*' para todos los del tipo. " +
                "Requerido si no se usa objectSpecs.", null),
            Optional("objectSpecs", "string",
                "Objetos de tipos distintos: 'Nombre1:Tipo1,Nombre2:Tipo2,...'. " +
                "Si se provee, ignora objectType y objectNames.", null),
            Optional("groupByType", "boolean",
                "Si true, genera un XPZ por tipo en lugar de uno combinado. " +
                "Aplica cuando la exportación abarca múltiples tipos. Default: false.", false),
            Optional("onlyStructure", "boolean",
                "Solo para Transaction/BC: exporta sin código, variables ni patterns. Default: false.", false),
            Optional("excludeParts", "string",
                "Parts a excluir de la copia exportada, separadas por coma. Soportadas: SourcePart, RulesPart, " +
                "EventsPart, VariablesPart, WebFormPart. Ej: 'WebFormPart' exporta la Transaction sin " +
                "su WebForm. Solo aplica a tipos que tienen esa Part; se ignora en el resto.", null)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string filePath    = GetString(parameters, "filePath");
            string objectType  = GetString(parameters, "objectType", null);
            string objectNames = GetString(parameters, "objectNames", null);
            string objectSpecs = GetString(parameters, "objectSpecs", null);
            bool groupByType   = GetBool(parameters, "groupByType");
            bool onlyStructure = GetBool(parameters, "onlyStructure");
#if GX16
            if (onlyStructure)
                return ToolResult.Fail(Gx16.Gx16Support.OnlyStructureUnavailable);
#endif
            string excludePartsRaw = GetString(parameters, "excludeParts", null);
            var excludeParts = string.IsNullOrWhiteSpace(excludePartsRaw)
                ? new List<string>()
                : excludePartsRaw.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();

            Log.Info($"[export_objects_xpz] Sesión={session.SessionId} " +
                     $"objectType='{objectType}' objectNames='{objectNames}' " +
                     $"objectSpecs='{objectSpecs}' groupByType={groupByType} onlyStructure={onlyStructure} " +
                     $"excludeParts='{excludePartsRaw}'");

            bool hasSpecs     = !string.IsNullOrWhiteSpace(objectSpecs);
            bool hasTypeNames = !string.IsNullOrWhiteSpace(objectType) &&
                                !string.IsNullOrWhiteSpace(objectNames);

            if (!hasSpecs && !hasTypeNames)
                return ToolResult.Fail(
                    "Proveer 'objectSpecs' O la combinación 'objectType'+'objectNames'.");

            if (!filePath.EndsWith(".xpz", StringComparison.OrdinalIgnoreCase))
                return ToolResult.Fail("filePath debe terminar en .xpz (ej: C:\\exports\\objetos.xpz).");

            var kb = UIServices.KB?.CurrentKB;
            if (kb == null)
                return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            var model = GetCurrentModel();
            if (model == null)
                return ToolResult.Fail("No hay modelo de diseño activo.");

            try
            {
                var dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var objects = hasSpecs
                    ? ResolveFromSpecs(model, objectSpecs)
                    : ResolveByTypeAndNames(model, objectNames.Trim(), objectType.Trim());

                if (objects.Count == 0)
                    return ToolResult.Fail(
                        "No se encontraron objetos que coincidan con los criterios especificados.");

                var ts = DateTime.Now.ToString("yyyyMMddHHmmss");

                if (groupByType && objects.Select(o => o.GetTypeName()).Distinct().Count() > 1)
                    return ExportGrouped(kb, objects, filePath, ts, onlyStructure, excludeParts);

                return ExportSingle(kb, objects, filePath, ts, onlyStructure, excludeParts);
            }
            catch (Exception ex)
            {
                Log.Error("Error en export_objects_xpz.", ex);
                return ToolResult.Fail(BuildSaveError("exportar objetos a XPZ", ex));
            }
        }

        // ── Resolución ───────────────────────────────────────────────────────

        private static List<KBObject> ResolveByTypeAndNames(
            KBModel model, string objectNames, string objectType)
        {
            IEnumerable<KBObject> source;

            if (string.Equals(objectType, "*", StringComparison.OrdinalIgnoreCase))
            {
                source = model.Objects.GetAll().Where(o => !GxBrain.Core.Tools.InternalObjectNames.IsInternal(o.Name));
            }
            else
            {
                var typeDesc = KBObjectDescriptor.Get(objectType);
                if (typeDesc == null) return new List<KBObject>();
                source = model.Objects.GetAll().Where(o => o.Type == typeDesc.Id).Where(o => !GxBrain.Core.Tools.InternalObjectNames.IsInternal(o.Name));
            }

            if (objectNames == "*")
                return source.ToList();

            var names = objectNames.Split(',')
                .Select(n => n.Trim())
                .Where(n => !string.IsNullOrEmpty(n))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            return source.Where(o => names.Contains(o.Name)).ToList();
        }

        private static List<KBObject> ResolveFromSpecs(KBModel model, string objectSpecs)
        {
            var collected = new Dictionary<EntityKey, KBObject>();

            foreach (var pair in objectSpecs.Split(','))
            {
                var parts = pair.Trim().Split(':');
                if (parts.Length != 2) continue;

                var name = parts[0].Trim();
                var type = parts[1].Trim();
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(type)) continue;

                List<KBObject> resolved;
                if (name == "*")
                {
                    resolved = ResolveByTypeAndNames(model, "*", type);
                }
                else
                {
                    var obj = FindObject(model, name, type);
                    resolved = obj != null ? new List<KBObject> { obj } : new List<KBObject>();
                }

                foreach (var o in resolved)
                    if (!collected.ContainsKey(o.Key))
                        collected[o.Key] = o;
            }

            return collected.Values.ToList();
        }

        // ── Exportación ──────────────────────────────────────────────────────

        private ToolResult ExportSingle(KnowledgeBase kb, List<KBObject> objects,
            string filePath, string ts, bool onlyStructure, List<string> excludeParts)
        {
            filePath = ApplyTimestamp(filePath, ts);
            var exporter = XpzServiceAccessor.CreateExporter(kb, filePath);
            if (exporter == null)
                return ToolResult.Fail("No se pudo obtener el servicio de exportación del SDK GeneXus.");

            foreach (var obj in objects)
                XpzServiceAccessor.AddObjectToExporter(exporter, obj);

            if (onlyStructure)
                XpzServiceAccessor.SetOnlyStructures(exporter);
            if (excludeParts.Count > 0)
                XpzServiceAccessor.SetExcludeParts(exporter, excludeParts);

            if (!XpzServiceAccessor.Export(exporter))
                return ToolResult.Fail($"GeneXus no pudo exportar a '{filePath}': revisar el Output del IDE.");
            var fileInfo = new FileInfo(filePath);

            return ToolResult.Ok(new
            {
                mode          = "single",
                exportedCount = objects.Count,
                filePath,
                sizeBytes     = fileInfo.Exists ? fileInfo.Length : 0L,
                onlyStructure,
                excludeParts
            });
        }

        private ToolResult ExportGrouped(KnowledgeBase kb, List<KBObject> objects,
            string filePath, string ts, bool onlyStructure, List<string> excludeParts)
        {
            var fileBase = Path.Combine(
                Path.GetDirectoryName(filePath) ?? string.Empty,
                Path.GetFileNameWithoutExtension(filePath));

            var results = new List<object>();
            var failed = new List<string>();

            foreach (var group in objects.GroupBy(o => o.GetTypeName()))
            {
                var groupPath = $"{fileBase}_{group.Key}_{ts}.xpz";
                var groupList = group.ToList();

                var exporter = XpzServiceAccessor.CreateExporter(kb, groupPath);
                if (exporter == null) { failed.Add(groupPath); continue; }

                foreach (var obj in groupList)
                    XpzServiceAccessor.AddObjectToExporter(exporter, obj);

                if (onlyStructure)
                    XpzServiceAccessor.SetOnlyStructures(exporter);
                if (excludeParts.Count > 0)
                    XpzServiceAccessor.SetExcludeParts(exporter, excludeParts);

                if (!XpzServiceAccessor.Export(exporter)) { failed.Add(groupPath); continue; }
                var fi = new FileInfo(groupPath);

                results.Add(new
                {
                    typeName  = group.Key,
                    filePath  = groupPath,
                    count     = groupList.Count,
                    sizeBytes = fi.Exists ? fi.Length : 0L
                });
            }

            if (failed.Count > 0)
                return ToolResult.Fail($"GeneXus no pudo exportar: {string.Join(", ", failed)}. " +
                                       $"Grupos exportados: {results.Count}. Revisar el Output del IDE.");

            return ToolResult.Ok(new
            {
                mode          = "groupedByType",
                groupCount    = results.Count,
                onlyStructure,
                excludeParts,
                files         = results
            });
        }

        private static string ApplyTimestamp(string filePath, string ts)
        {
            var nameNoExt = Path.GetFileNameWithoutExtension(filePath);
            if (Regex.IsMatch(nameNoExt, @"_\d{14}$"))
                return filePath;

            return Path.Combine(
                Path.GetDirectoryName(filePath) ?? string.Empty,
                nameNoExt + "_" + ts + ".xpz");
        }
    }
}
