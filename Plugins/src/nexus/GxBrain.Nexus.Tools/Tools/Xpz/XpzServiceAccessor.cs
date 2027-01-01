using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.Common.Services;
using Artech.Genexus.Common.Parts;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Extensions;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Xpz
{
    /// <summary>
    /// Wraps IKnowledgeManagerService for XPZ export and import operations.
    /// All methods resolve the service via Services.Provider at call time.
    /// </summary>
    internal static class XpzServiceAccessor
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(XpzServiceAccessor));

        // ── Context classes ──────────────────────────────────────────────────

        private class ExporterContext
        {
            public KnowledgeBase Kb { get; }
            public string FilePath { get; }
            public List<KBObject> Objects { get; } = new List<KBObject>();
            public bool OnlyStructures { get; set; }
            public List<string> ExcludeParts { get; } = new List<string>();

            public ExporterContext(KnowledgeBase kb, string filePath)
            {
                Kb = kb;
                FilePath = filePath;
            }
        }

        // Parts que se pueden excluir de una copia en memoria antes de exportar (ver
        // BuildObjectsWithExcludedParts). No hay mecanismo nativo del SDK para exportación
        // selectiva por Part (ExportOptions opera siempre a nivel de objeto completo) — esto
        // clona el objeto vía IKnowledgeManagerService.Clone() y quita la Part de la COPIA;
        // el objeto original de la KB nunca se toca ni se guarda.
        // GxPart.Form (Win32/mobile) queda afuera a propósito: el tipo SDK real para esa Part
        // no está verificado en ningún otro lugar del proyecto (nadie hace Parts.Get<T>() para
        // Win32/mobile hoy) — mejor no soportarlo que adivinar un tipo.
        private static readonly HashSet<string> ExcludablePartNames = new HashSet<string>(
            new[] { GxPart.Source, GxPart.Rules, GxPart.Events, GxPart.Variables, GxPart.WebForm },
            StringComparer.OrdinalIgnoreCase);

        private class ImporterContext
        {
            public KnowledgeBase Kb { get; }
            public string FilePath { get; }
            public bool Overwrite { get; }

            public ImporterContext(KnowledgeBase kb, string filePath, bool overwrite)
            {
                Kb = kb;
                FilePath = filePath;
                Overwrite = overwrite;
            }
        }

        // ── Contract methods (6) ─────────────────────────────────────────────

        internal static object CreateExporter(KnowledgeBase kb, string filePath)
            => new ExporterContext(kb, filePath);

        internal static bool AddObjectToExporter(object exporter, KBObject obj)
        {
            if (exporter is ExporterContext ctx)
            {
                ctx.Objects.Add(obj);
                return true;
            }
            Log.Warn("AddObjectToExporter: exporter no es un ExporterContext válido.");
            return false;
        }

        internal static void SetOnlyStructures(object exporter)
        {
            if (exporter is ExporterContext ctx)
                ctx.OnlyStructures = true;
            else
                Log.Warn("SetOnlyStructures: exporter no es un ExporterContext válido.");
        }

        internal static void SetExcludeParts(object exporter, IEnumerable<string> partNames)
        {
            if (exporter is ExporterContext ctx)
                ctx.ExcludeParts.AddRange((partNames ?? Enumerable.Empty<string>())
                    .Where(p => !string.IsNullOrWhiteSpace(p)));
            else
                Log.Warn("SetExcludeParts: exporter no es un ExporterContext válido.");
        }

        internal static bool Export(object exporter)
        {
            if (exporter is ExporterContext ctx)
            {
                var objectsToExport = ctx.ExcludeParts.Count > 0
                    ? BuildObjectsWithExcludedParts(ctx.Objects, ctx.ExcludeParts)
                    : ctx.Objects;
                return ExportObjects(ctx.Kb.DesignModel, objectsToExport, ctx.FilePath, ctx.OnlyStructures);
            }
            Log.Warn("Export: exporter no es un ExporterContext válido.");
            return false;
        }

        // ── Exportación con Parts excluidas (copia en memoria, objeto original intacto) ─────

        // Por cada objeto: si excludeParts no aplica a su tipo (KbObjectPartRegistry), se exporta
        // tal cual. Si aplica, clona el objeto y quita SOLO esas Parts de la copia. Si Clone()
        // falla, se corta con excepción (no se exporta el objeto completo sin avisar — el usuario
        // pidió explícitamente excluir algo, silenciarlo sería exportar contenido no deseado).
        private static List<KBObject> BuildObjectsWithExcludedParts(List<KBObject> objects, List<string> excludeParts)
        {
            var unknown = excludeParts.Where(p => !ExcludablePartNames.Contains(p)).ToList();
            if (unknown.Count > 0)
                Log.Warn($"excludeParts contiene valores no soportados (se ignoran): {string.Join(", ", unknown)}. " +
                         $"Soportados: {string.Join(", ", ExcludablePartNames)}.");

            var service = GetKnowledgeManagerService();
            if (service == null)
                throw new InvalidOperationException(
                    "No se pudo obtener IKnowledgeManagerService para clonar objetos (excludeParts requiere Clone()).");

            var result = new List<KBObject>();
            foreach (var obj in objects)
            {
                var applicable = excludeParts
                    .Where(p => ExcludablePartNames.Contains(p) && KbObjectPartRegistry.HasPart(obj.GetTypeName(), p))
                    .ToList();

                if (applicable.Count == 0)
                {
                    result.Add(obj);
                    continue;
                }

                var clone = service.Clone(obj);
                if (clone == null)
                    throw new InvalidOperationException(
                        $"Clone('{obj.Name}') devolvió null — no se puede exportar excluyendo Parts para este objeto.");

                foreach (var partName in applicable)
                    RemovePartFromClone(clone, partName);

                Log.Info($"'{obj.Name}': exportado desde una copia en memoria sin {string.Join(", ", applicable)} " +
                         "— el objeto original de la KB no se modifica ni se guarda.");
                result.Add(clone);
            }
            return result;
        }

        private static void RemovePartFromClone(KBObject clone, string partName)
        {
            switch (partName)
            {
                case GxPart.Source:
                    var src = clone.Parts.Get<SourcePart>();
                    if (src != null) clone.Parts.RemoveValue(src);
                    break;
                case GxPart.Rules:
                    var rules = clone.Parts.Get<RulesPart>();
                    if (rules != null) clone.Parts.RemoveValue(rules);
                    break;
                case GxPart.Events:
                    var events = clone.Parts.Get<EventsPart>();
                    if (events != null) clone.Parts.RemoveValue(events);
                    break;
                case GxPart.Variables:
                    var vars = clone.Parts.Get<VariablesPart>();
                    if (vars != null) clone.Parts.RemoveValue(vars);
                    break;
                case GxPart.WebForm:
                    var wf = clone.Parts.Get<WebFormPart>();
                    if (wf != null) clone.Parts.RemoveValue(wf);
                    break;
            }
        }

        internal static object CreateImporter(KnowledgeBase kb, string filePath, bool overwrite)
            => new ImporterContext(kb, filePath, overwrite);

        internal static int Import(object importer)
        {
            if (importer is ImporterContext ctx)
                return ImportXpz(ctx.Kb.DesignModel, ctx.FilePath, ctx.Overwrite);

            Log.Warn("Import: importer no es un ImporterContext válido.");
            return -1;
        }

        // ── Export (internal implementation) ────────────────────────────────

        /// <summary>
        /// Exports a list of KBObjects to an XPZ file.
        /// Returns true on success.
        /// </summary>
        internal static bool ExportObjects(KBModel model, IEnumerable<KBObject> objects,
            string outputFilePath, bool onlyStructures = false)
        {
            var service = GetKnowledgeManagerService();
            if (service == null) return false;

            try
            {
#if GX16
                // ExportOptions no tiene OnlyStructuresForTransactions en GX16; las tools rechazan antes onlyStructure.
                if (onlyStructures)
                    throw new NotSupportedException(Gx16.Gx16Support.OnlyStructureUnavailable);
                var options = new ExportOptions();
#else
                var options = new ExportOptions
                {
                    OnlyStructuresForTransactions = onlyStructures
                };
#endif

                var objectList = objects.ToList();
                Log.Info($"Exportando {objectList.Count} objetos a '{outputFilePath}'.");

                bool ok = service.Export(model, objectList, outputFilePath, options);
                if (!ok)
                    Log.Warn($"IKnowledgeManagerService.Export retornó false para '{outputFilePath}'.");

                return ok;
            }
            catch (Exception ex)
            {
                Log.Error($"Error exportando a XPZ '{outputFilePath}'.", ex);
                throw;
            }
        }

        // ── Import (internal implementation) ────────────────────────────────

        /// <summary>
        /// Imports an XPZ file into the KB model.
        /// Returns the number of items imported, or -1 on failure.
        /// </summary>
        internal static int ImportXpz(KBModel model, string filePath, bool overwrite = false)
        {
            var service = GetKnowledgeManagerService();
            if (service == null) return -1;

            try
            {
                var options = overwrite ? ImportOptions.FullOverwrite : ImportOptions.Default;
                Log.Info($"Importando XPZ '{filePath}' (overwrite={overwrite}).");

                var importer = service.PrepareImport(filePath, model, options);
                if (importer == null)
                {
                    Log.Warn($"PrepareImport retornó null para '{filePath}'.");
                    return -1;
                }

                bool ok = importer.Import();
                if (!ok)
                    Log.Warn($"IKnowledgeManagerImport.Import() retornó false para '{filePath}'.");

                int count = importer.Items?.Count() ?? (ok ? 1 : 0);
                Log.Info($"Import completado: {count} items procesados.");
                return ok ? count : -1;
            }
            catch (Exception ex)
            {
                Log.Error($"Error importando XPZ '{filePath}'.", ex);
                throw;
            }
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        private static IKnowledgeManagerService GetKnowledgeManagerService()
        {
            try
            {
                IKnowledgeManagerService svc;
                if (Services.Provider.TryGetService(out svc) && svc != null)
                    return svc;

                Log.Warn("IKnowledgeManagerService no disponible en Services.Provider.");
                return null;
            }
            catch (Exception ex)
            {
                Log.Error("Error obteniendo IKnowledgeManagerService.", ex);
                return null;
            }
        }
    }
}
