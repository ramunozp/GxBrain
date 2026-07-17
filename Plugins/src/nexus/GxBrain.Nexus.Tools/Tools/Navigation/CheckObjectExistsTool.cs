using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Navigation
{
    public class CheckObjectExistsTool : KbToolBase
    {
        public override string Name => "check_object_exists";

        public override string Description =>
            "Verifica si existe un objeto con el nombre y tipo dados en la Knowledge Base. " +
            "Retorna {exists: bool, objectType: string, objectName: string}.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto GeneXus a verificar"),
            Optional("objectType", "string",
                "Tipo del objeto (Transaction, Procedure, WebPanel, etc.). " +
                "Si se omite, busca en todos los tipos.",
                null, KbObjectPartRegistry.AllTypes as List<string>)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");

            Log.Info($"[Sesión {session.SessionId}] Verificando existencia de '{type}:{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = string.IsNullOrWhiteSpace(type)
                    ? FindObject(model, name, null)
                    : FindObject(model, name, type);

                var resolvedType = obj?.TypeDescriptor?.Name ?? type ?? "unknown";

                return ToolResult.Ok(new
                {
                    exists     = obj != null,
                    objectName = name,
                    objectType = resolvedType
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en check_object_exists para '{name}'.", ex);
                throw;
            }
        }
    }
}
