using System;
using System.Collections.Generic;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Xpz;

namespace GxBrain.Nexus.Tools.Tools.Crud
{
    public class DeleteObjectTool : KbToolBase
    {
        private readonly IRecycleBinRepository _recycleBin;

        public DeleteObjectTool(IRecycleBinRepository recycleBin = null)
        {
            _recycleBin = recycleBin;
        }

        public override string Name => "delete_object";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Elimina permanentemente un objeto de la Knowledge Base. " +
            "El objeto se guarda en la papelera de reciclaje antes de borrarse " +
            "(si la papelera está activa) y puede restaurarse con restore_object. " +
            "Usar check_object_exists primero para confirmar que existe.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto a eliminar"),
            Optional("objectType", "string", "Tipo del objeto. Si se omite, se auto-detecta.", null),
            Required("confirm",    "boolean",
                "Debe ser true para confirmar la eliminación. false retorna error de seguridad."),
            Optional("skipRecycleBin", "boolean",
                "Uso interno (DryRun/Sentinel): true evita guardar en la papelera — para limpieza de " +
                "objetos temporales de validación, que nunca deben aparecer como borrados reales. " +
                "No usar desde el LLM/chat.", false)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name    = GetString(parameters, "objectName");
            string type    = GetString(parameters, "objectType");
            bool   confirm = GetBool(parameters, "confirm");
            bool   skipRecycleBin = GetBool(parameters, "skipRecycleBin");

            if (!confirm)
                return ToolResult.Fail("Eliminación no confirmada. Pasar confirm=true para proceder.");

            Log.Info($"[Sesión {session.SessionId}] Eliminando objeto '{type}:{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, type);
                if (obj == null)
                {
                    var typeHint = string.IsNullOrWhiteSpace(type) ? string.Empty : $" ({type})";
                    return ToolResult.Fail($"Objeto '{name}'{typeHint} no encontrado en la KB.");
                }
                if (string.IsNullOrWhiteSpace(type))
                    type = obj.TypeDescriptor?.Name ?? obj.Type.ToString();

                // Guardar en papelera antes de borrar (best-effort: no bloquea el borrado).
                // skipRecycleBin=true (DryRunEngine limpiando SUS objetos GxBTemp_ temporales) — antes
                // de conectar _recycleBin de verdad esto no se notaba (siempre era null); una vez
                // conectado, cada validate_plan/Sentinel llenaba la papelera real con basura de
                // validación (bug real, reproducido: 12+ entradas GxBTemp_ en pocos minutos de uso).
                if (_recycleBin != null && !skipRecycleBin)
                {
                    try
                    {
                        var kb = UIServices.KB?.CurrentKB;
                        if (kb != null)
                        {
                            var xpzBase64 = XpzMemoryExporter.ExportToBase64(kb, obj);
                            _recycleBin.Save(session.KbPath, name, type, xpzBase64);
                            Log.Info($"Papelera: '{type}:{name}' guardado.");
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"Papelera: no se pudo guardar '{type}:{name}': {ex.Message}. " +
                                 "El borrado continúa.");
                    }
                }

                obj.Delete();
                return ToolResult.Ok(new { deleted = $"{type}:{name}" });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en delete_object '{type}:{name}'.", ex);
                throw;
            }
        }
    }
}
