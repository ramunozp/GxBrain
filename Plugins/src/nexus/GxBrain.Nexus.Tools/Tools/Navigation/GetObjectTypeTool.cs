using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Navigation
{
    public class GetObjectTypeTool : KbToolBase
    {
        public override string Name => "get_object_type";

        public override string Description =>
            "Retorna el tipo GeneXus de un objeto dado su nombre " +
            "(Transaction, Procedure, WebPanel, SDT, Domain, etc.).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto cuyo tipo se quiere conocer")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            Log.Info($"[Sesión {session.SessionId}] Obteniendo tipo de objeto '{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, null);
                if (obj == null)
                    return ToolResult.Fail($"Objeto '{name}' no encontrado en la KB.");

                return ToolResult.Ok(new
                {
                    objectName = name,
                    objectType = obj.TypeDescriptor?.Name ?? obj.Type.ToString()
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_object_type para '{name}'.", ex);
                throw;
            }
        }
    }
}
