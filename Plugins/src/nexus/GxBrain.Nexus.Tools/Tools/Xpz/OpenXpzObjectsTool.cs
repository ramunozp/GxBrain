using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Xpz
{
    public class OpenXpzObjectsTool : KbToolBase
    {
        public override string Name => "open_xpz_objects";

        public override string Description =>
            "Lee un XPZ y abre en el editor de GeneXus los objetos que existen en la KB actual. " +
            "Reporta cuáles no se encontraron. No importa el XPZ.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("filePath", "string",
                "Ruta absoluta del archivo .xpz")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string filePath = GetString(parameters, "filePath");

            Log.Info($"[Sesión {session.SessionId}] open_xpz_objects: '{filePath}'.");

            if (!File.Exists(filePath))
                return ToolResult.Fail($"Archivo no encontrado: '{filePath}'.");

            if (!filePath.EndsWith(".xpz", StringComparison.OrdinalIgnoreCase))
                return ToolResult.Fail("El archivo debe tener extensión .xpz.");

            try
            {
                var xpzObjects = XpzFileReader.ReadObjects(filePath);
                if (xpzObjects.Count == 0)
                    return ToolResult.Ok(new
                    {
                        opened   = new object[0],
                        notFound = new object[0],
                        message  = "El XPZ no contiene objetos reconocibles."
                    });

                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var opened   = new List<object>();
                var notFound = new List<object>();

                foreach (var entry in xpzObjects)
                {
                    var kbObj = FindObject(model, entry.Name, entry.Type);
                    if (kbObj == null)
                    {
                        notFound.Add(new { entry.Name, entry.Type });
                        Log.Info($"open_xpz_objects: '{entry.Type}:{entry.Name}' no existe en KB.");
                        continue;
                    }

                    bool ok = TryOpenInEditor(kbObj);
                    if (ok)
                        opened.Add(new { entry.Name, entry.Type });
                    else
                        notFound.Add(new
                        {
                            entry.Name,
                            entry.Type,
                            reason = "Existe en KB pero no se pudo abrir en el editor."
                        });
                }

                return ToolResult.Ok(new { opened, notFound });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en open_xpz_objects.", ex);
                throw;
            }
        }

        // Abre el objeto con la API real del SDK (igual que NavigationHandler), no por reflexión.
        private static bool TryOpenInEditor(Artech.Architecture.Common.Objects.KBObject obj)
        {
            try
            {
                var docMgr = UIServices.DocumentManager;
                if (docMgr != null) { docMgr.OpenDocument(obj, new OpenDocumentOptions()); return true; }
            }
            catch (Exception ex)
            {
                GxLogger.For(typeof(OpenXpzObjectsTool))
                    .Warn($"DocumentManager.OpenDocument falló para '{obj.Name}': {ex.Message}");
            }

            try
            {
                var objsSvc = UIServices.Objects;
                if (objsSvc != null) { objsSvc.Open(obj, new OpenDocumentOptions()); return true; }
            }
            catch (Exception ex)
            {
                GxLogger.For(typeof(OpenXpzObjectsTool))
                    .Warn($"Objects.Open falló para '{obj.Name}': {ex.Message}");
            }
            return false;
        }
    }
}
