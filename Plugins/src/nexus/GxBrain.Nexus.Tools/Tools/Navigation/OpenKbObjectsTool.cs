using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Artech.Architecture.Common.Descriptors;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Navigation
{
    public class OpenKbObjectsTool : KbToolBase
    {
        public override string Name => "open_kb_objects";

        public override string Description =>
            "Busca objetos en la KB por nombre (substring) y/o tipo, y los abre en el editor de GeneXus. " +
            "Reporta cuáles se abrieron y cuáles no se encontraron.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("nameFilter", "string",
                "Texto para filtrar por nombre (substring case-insensitive, ej: 'gx' abre todos los que contienen 'gx')"),
            Optional("objectType", "string",
                "Filtrar por tipo de objeto (Transaction, Procedure, WebPanel, etc.)",
                null, KbObjectPartRegistry.AllTypes as List<string>)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string nameFilter  = GetString(parameters, "nameFilter");
            string objectType  = GetString(parameters, "objectType");

            Log.Info($"[Sesión {session.SessionId}] open_kb_objects: nameFilter='{nameFilter}' type='{objectType}'.");

            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var query = model.Objects.GetAll().AsEnumerable().Where(o => !GxBrain.Core.Tools.InternalObjectNames.IsInternal(o.Name));

                if (!string.IsNullOrWhiteSpace(objectType))
                {
                    var typeDesc = KBObjectDescriptor.Get(objectType);
                    if (typeDesc != null)
                        query = query.Where(o => o.Type == typeDesc.Id);
                }

                query = query.Where(o =>
                    o.Name.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) >= 0);

                var matches = query.ToList();
                if (matches.Count == 0)
                    return ToolResult.Ok(new
                    {
                        opened   = new object[0],
                        notFound = new object[0],
                        message  = $"No se encontraron objetos con nombre que contenga '{nameFilter}'."
                    });

                // Coincidencia EXACTA manda: si un objeto se llama exactamente así, abrir SOLO ese.
                var exact = matches.FirstOrDefault(o =>
                    string.Equals(o.Name, nameFilter, StringComparison.OrdinalIgnoreCase));
                if (exact != null)
                {
                    matches = new List<Artech.Architecture.Common.Objects.KBObject> { exact };
                }
                else if (matches.Count > 1)
                {
                    // Sin nombre exacto y varios parciales → NO abrir; listar y pedir desambiguación.
                    var candidates = matches
                        .Select(o => new { name = o.Name, objectType = o.TypeDescriptor?.Name ?? o.Type.ToString() })
                        .ToList();
                    return ToolResult.Ok(new
                    {
                        needsDisambiguation = true,
                        candidates,
                        message = $"Hay {matches.Count} objetos cuyo nombre contiene '{nameFilter}', pero ninguno se llama exactamente así. " +
                                  "Muéstrale la lista al usuario y pregúntale cuál abrir (que lo indique por su nombre exacto). NO abras ninguno todavía."
                    });
                }
                // (sin exacto y un solo candidato → se abre ese, abajo)

                var opened   = new List<object>();
                var notFound = new List<object>();

                foreach (var kbObj in matches)
                {
                    string typeName = kbObj.TypeDescriptor?.Name ?? kbObj.Type.ToString();
                    bool ok = TryOpenInEditor(kbObj);
                    if (ok)
                        opened.Add(new { name = kbObj.Name, objectType = typeName });
                    else
                        notFound.Add(new
                        {
                            name       = kbObj.Name,
                            objectType = typeName,
                            reason     = "Existe en KB pero no se pudo abrir en el editor."
                        });
                }

                return ToolResult.Ok(new { opened, notFound });
            }
            catch (Exception ex)
            {
                Log.Error("Error en open_kb_objects.", ex);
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
                GxLogger.For(typeof(OpenKbObjectsTool))
                    .Warn($"DocumentManager.OpenDocument falló para '{obj.Name}': {ex.Message}");
            }

            try
            {
                var objsSvc = UIServices.Objects;
                if (objsSvc != null) { objsSvc.Open(obj, new OpenDocumentOptions()); return true; }
            }
            catch (Exception ex)
            {
                GxLogger.For(typeof(OpenKbObjectsTool))
                    .Warn($"Objects.Open falló para '{obj.Name}': {ex.Message}");
            }
            return false;
        }
    }
}
