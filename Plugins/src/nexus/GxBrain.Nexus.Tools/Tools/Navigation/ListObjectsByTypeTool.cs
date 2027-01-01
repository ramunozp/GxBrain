using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Descriptors;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Navigation
{
    public class ListObjectsByTypeTool : KbToolBase
    {
        public override string Name => "list_objects_by_type";

        public override string Description =>
            "Lista todos los objetos de un tipo específico en la KB " +
            "(ej: todos los Procedures, todas las Transactions). " +
            "Retorna nombre, descripción y módulo de cada objeto.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectType", "string",
                "Tipo de objeto a listar (Transaction, Procedure, WebPanel, SDT, Domain, etc.)",
                KbObjectPartRegistry.AllTypes as List<string>),
            Optional("maxResults", "integer", "Máximo de resultados a retornar", 100)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string type       = GetString(parameters, "objectType");
            int    maxResults = GetInt(parameters, "maxResults", 100);

            Log.Info($"[Sesión {session.SessionId}] Listando objetos de tipo '{type}'.");
            try
            {
                if (!KbObjectPartRegistry.IsKnownType(type))
                    return ToolResult.Fail($"Tipo desconocido: '{type}'.");

                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var typeDesc = KBObjectDescriptor.Get(type);
                var query    = model.Objects.GetAll().AsEnumerable();

                // Primero el tipo: así el nombre solo se lee en los objetos que se van a contar.
                if (typeDesc != null)
                    query = query.Where(o => o.Type == typeDesc.Id);
                query = query.Where(o => !GxBrain.Core.Tools.InternalObjectNames.IsInternal(o.Name));

                var objects = ListCut.Take(query, maxResults, out int total)
                    .Select(o => new
                    {
                        name        = o.Name,
                        description = o.Description,
                        module      = o.Module?.Name
                    })
                    .ToList();

                return ToolResult.Ok(ListCut.Describe(
                    new { objectType = type, count = objects.Count, objects },
                    objects.Count, total, "maxResults"));
            }
            catch (Exception ex)
            {
                Log.Error($"Error en list_objects_by_type para '{type}'.", ex);
                throw;
            }
        }
    }
}
