using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Descriptors;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Navigation
{
    public class SearchKbObjectsTool : KbToolBase
    {
        public override string Name => "search_kb_objects";

        public override string Description =>
            "Busca objetos en la Knowledge Base por nombre parcial, tipo y/o descripción. " +
            "Retorna lista con nombre, tipo y descripción de cada coincidencia.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Optional("nameFilter", "string",
                "Texto para filtrar por nombre (búsqueda parcial, case-insensitive)"),
            Optional("objectType", "string",
                "Filtrar por tipo de objeto (Transaction, Procedure, WebPanel, etc.)",
                null, KbObjectPartRegistry.AllTypes as List<string>),
            Optional("descriptionFilter", "string",
                "Texto para filtrar por descripción del objeto"),
            Optional("maxResults", "integer",
                "Número máximo de resultados a retornar", 50)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string nameFilter = GetString(parameters, "nameFilter");
            string type       = GetString(parameters, "objectType");
            string descFilter = GetString(parameters, "descriptionFilter");
            int    maxResults = GetInt(parameters, "maxResults", 50);

            Log.Info($"[Sesión {session.SessionId}] Buscando objetos. " +
                     $"Nombre='{nameFilter}' Tipo='{type}' Desc='{descFilter}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var query = model.Objects.GetAll().AsEnumerable();
                // Los temporales de GxBrain no se muestran; solo la limpieza interna los pide (ver InternalObjectNames).
                if (!GetBool(parameters, GxBrain.Core.Tools.InternalObjectNames.IncludeInternalParameter, false))
                    query = query.Where(o => !GxBrain.Core.Tools.InternalObjectNames.IsInternal(o.Name));

                if (!string.IsNullOrWhiteSpace(type))
                {
                    var typeDesc = KBObjectDescriptor.Get(type);
                    if (typeDesc != null)
                        query = query.Where(o => o.Type == typeDesc.Id);
                }

                if (!string.IsNullOrWhiteSpace(nameFilter))
                    query = query.Where(o =>
                        o.Name.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) >= 0);

                if (!string.IsNullOrWhiteSpace(descFilter))
                    query = query.Where(o =>
                        (o.Description ?? string.Empty).IndexOf(descFilter, StringComparison.OrdinalIgnoreCase) >= 0);

                var results = ListCut.Take(query, maxResults, out int total)
                    .Select(o => new
                    {
                        name        = o.Name,
                        objectType  = o.TypeDescriptor?.Name ?? o.Type.ToString(),
                        description = o.Description
                    })
                    .ToList();

                return ToolResult.Ok(ListCut.Describe(
                    new { count = results.Count, objects = results },
                    results.Count, total, "maxResults"));
            }
            catch (Exception ex)
            {
                Log.Error("Error en search_kb_objects.", ex);
                throw;
            }
        }
    }
}
