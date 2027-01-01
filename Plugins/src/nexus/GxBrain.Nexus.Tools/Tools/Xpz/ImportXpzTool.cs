using System;
using System.Collections.Generic;
using System.IO;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Xpz
{
    public class ImportXpzTool : KbToolBase
    {
        public override string Name => "import_xpz";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Importa objetos desde un archivo XPZ a la KB activa. " +
            "Proporcionar la ruta absoluta al archivo .xpz.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("filePath", "string",
                "Ruta absoluta del archivo .xpz a importar"),
            Optional("overwrite", "boolean",
                "Si true, sobreescribe objetos existentes en la KB. Default: false",
                false)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string filePath  = GetString(parameters, "filePath");
            bool   overwrite = GetBool(parameters, "overwrite");

            Log.Info($"[Sesión {session.SessionId}] import_xpz: '{filePath}' overwrite={overwrite}.");

            if (!File.Exists(filePath))
                return ToolResult.Fail($"Archivo no encontrado: '{filePath}'.");

            if (!filePath.EndsWith(".xpz", StringComparison.OrdinalIgnoreCase))
                return ToolResult.Fail("El archivo debe tener extensión .xpz.");

            var kb = UIServices.KB?.CurrentKB;
            if (kb == null)
                return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            try
            {
                var importer = XpzServiceAccessor.CreateImporter(kb, filePath, overwrite);
                if (importer == null)
                    return ToolResult.Fail(
                        "No se pudo obtener el servicio de importación del SDK GeneXus.");

                int count = XpzServiceAccessor.Import(importer);
                var failure = XpzImportOutcome.FailureMessage(count, $"'{filePath}'");
                if (failure != null)
                    return ToolResult.Fail(failure);

                return ToolResult.Ok(new
                {
                    importedCount = count,
                    filePath,
                    overwrite
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en import_xpz '{filePath}'.", ex);
                return ToolResult.Fail(BuildSaveError($"importar '{filePath}'", ex));
            }
        }
    }
}
