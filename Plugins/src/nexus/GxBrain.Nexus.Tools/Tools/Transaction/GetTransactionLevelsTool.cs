using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    public class GetTransactionLevelsTool : KbToolBase
    {
        private static readonly List<string> _applicable = new List<string> { "Transaction", "BC" };

        public override string Name => "get_transaction_levels";

        public override string Description =>
            "Obtiene los niveles (jerarquía) de una Transaction. " +
            "Retorna cada nivel con nombre de tabla y cantidad de atributos. attributeCount incluye los inferidos " +
            "(no son columnas); inferredAttributeCount dice cuántos (null si el nivel no tiene tabla).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre de la Transaction"),
            Required("objectType", "string", "Transaction o BC",
                new List<string> { "Transaction", "BC" })
        );

        public override IReadOnlyList<string> ApplicableTypes => _applicable;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name       = GetString(parameters, "objectName");
            string objectType = GetString(parameters, "objectType");

            Log.Info($"[Sesión {session.SessionId}] Obteniendo niveles de '{objectType}:{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, objectType) as Artech.Genexus.Common.Objects.Transaction;
                if (obj == null)
                    return ToolResult.Fail($"Transaction '{name}' no encontrada en la KB.");

                var levels = obj.Structure.GetLevels()
                    .Select((lvl, idx) => new
                    {
                        levelIndex      = idx,
                        levelName       = lvl.Name,
                        associatedTable = lvl.AssociatedTable?.Name,
                        attributeCount  = lvl.Attributes.Count,
                        inferredAttributeCount = lvl.AssociatedTable == null
                            ? (int?)null
                            : lvl.Attributes.Count(a => a.IsInferred)
                    })
                    .ToList();

                return ToolResult.Ok(new
                {
                    transactionName = name,
                    levelCount      = levels.Count,
                    levels
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_transaction_levels de '{name}'.", ex);
                throw;
            }
        }
    }
}
