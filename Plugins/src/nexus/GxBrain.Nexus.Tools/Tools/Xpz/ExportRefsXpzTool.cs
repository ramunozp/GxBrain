using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Services;
using Artech.Udm.Framework;
using Artech.Udm.Framework.References;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Xpz
{
    public class ExportRefsXpzTool : KbToolBase
    {
        public override string Name => "export_refs_xpz";

        public override string Description =>
            "Exporta un objeto de la KB junto con sus referencias directas (1 nivel) a un XPZ. " +
            "direction='calls': el objeto y todo lo que él llama directamente. " +
            "direction='callers': el objeto y todos los que lo llaman directamente. " +
            "direction='both': ambas direcciones combinadas en un XPZ.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto raíz"),
            Optional("objectType", "string",
                "Tipo del objeto raíz (Transaction, WebPanel, Procedure, etc.). Si se omite, se auto-detecta.", null),
            Required("direction", "string",
                "Dirección: 'calls' (lo que llama), 'callers' (los que lo llaman), 'both' (ambas)",
                new List<string> { "calls", "callers", "both" }),
            Required("filePath", "string",
                "Ruta absoluta del archivo .xpz a generar (ej: C:\\exports\\refs.xpz)"),
            Optional("onlyStructure", "boolean",
                "Solo para Transaction/BC: exporta sin código, variables ni patterns. Default: false.", false)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string objectName  = GetString(parameters, "objectName");
            string objectType  = GetString(parameters, "objectType");
            string direction   = GetString(parameters, "direction");
            string filePath    = GetString(parameters, "filePath");
            bool onlyStructure = GetBool(parameters, "onlyStructure");
#if GX16
            if (onlyStructure)
                return ToolResult.Fail(Gx16.Gx16Support.OnlyStructureUnavailable);
#endif

            Log.Info($"[export_refs_xpz] Sesión={session.SessionId} " +
                     $"object='{objectName}:{objectType}' direction='{direction}'");

            if (!filePath.EndsWith(".xpz", StringComparison.OrdinalIgnoreCase))
                return ToolResult.Fail("filePath debe terminar en .xpz");

            var kb = UIServices.KB?.CurrentKB;
            if (kb == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            var model = GetCurrentModel();
            if (model == null) return ToolResult.Fail("No hay modelo de diseño activo.");

            var root = FindObject(model, objectName, objectType);
            if (root == null)
            {
                var typeHint = string.IsNullOrWhiteSpace(objectType) ? string.Empty : $" ({objectType})";
                return ToolResult.Fail($"Objeto '{objectName}'{typeHint} no encontrado en la KB.");
            }
            if (string.IsNullOrWhiteSpace(objectType))
                objectType = root.TypeDescriptor?.Name ?? root.Type.ToString();

            try
            {
                var dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var objects = ResolveWithRefs(model, root, direction);

                filePath = ApplyTimestamp(filePath);
                var exporter = XpzServiceAccessor.CreateExporter(kb, filePath);
                if (exporter == null)
                    return ToolResult.Fail("No se pudo obtener el servicio de exportación del SDK GeneXus.");

                foreach (var obj in objects)
                    XpzServiceAccessor.AddObjectToExporter(exporter, obj);

                if (onlyStructure)
                    XpzServiceAccessor.SetOnlyStructures(exporter);

                if (!XpzServiceAccessor.Export(exporter))
                    return ToolResult.Fail($"GeneXus no pudo exportar a '{filePath}': revisar el Output del IDE.");
                var fileInfo = new FileInfo(filePath);

                return ToolResult.Ok(new
                {
                    rootObject    = $"{objectName}:{objectType}",
                    direction,
                    exportedCount = objects.Count,
                    filePath,
                    sizeBytes     = fileInfo.Exists ? fileInfo.Length : 0L,
                    onlyStructure
                });
            }
            catch (Exception ex)
            {
                Log.Error("Error en export_refs_xpz.", ex);
                return ToolResult.Fail(BuildSaveError($"exportar las referencias de '{objectName}'", ex));
            }
        }

        private static List<KBObject> ResolveWithRefs(KBModel model, KBObject root, string direction)
        {
            var collected = new Dictionary<EntityKey, KBObject> { { root.Key, root } };

            if (direction == "calls" || direction == "both")
            {
                foreach (EntityReference refEntry in root.GetReferences())
                {
                    var target = model.Objects.Get(refEntry.To);
                    if (target != null && !collected.ContainsKey(target.Key))
                        collected[target.Key] = target;
                }
            }

            if (direction == "callers" || direction == "both")
            {
                foreach (EntityReference refEntry in root.GetReferencesTo())
                {
                    var caller = model.Objects.Get(refEntry.From);
                    if (caller != null && !collected.ContainsKey(caller.Key))
                        collected[caller.Key] = caller;
                }
            }

            return new List<KBObject>(collected.Values);
        }

        private static string ApplyTimestamp(string filePath)
        {
            var nameNoExt = Path.GetFileNameWithoutExtension(filePath);
            if (Regex.IsMatch(nameNoExt, @"_\d{14}$"))
                return filePath;

            var ts = DateTime.Now.ToString("yyyyMMddHHmmss");
            return Path.Combine(
                Path.GetDirectoryName(filePath) ?? string.Empty,
                nameNoExt + "_" + ts + ".xpz");
        }
    }
}
