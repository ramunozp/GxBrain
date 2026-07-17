using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    public class GetTransactionAttributesTool : KbToolBase
    {
        private static readonly List<string> _applicable = new List<string> { "Transaction", "BC" };

        public override string Name => "get_transaction_attributes";

        public override string Description =>
            "Obtiene la lista de atributos de una Transaction o BC con sus propiedades: " +
            "nombre, tipo de dato, longitud, decimales, si es PK (*). Solo aplica a Transaction y BC.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre de la Transaction o BC"),
            Required("objectType", "string", "Transaction o BC",
                new List<string> { "Transaction", "BC" }),
            Optional("levelIndex", "integer", "Índice de nivel (0 = nivel raíz). Por defecto: 0.", 0)
        );

        public override IReadOnlyList<string> ApplicableTypes => _applicable;
        public override string RequiredPart => GxPart.Table;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name       = GetString(parameters, "objectName");
            string objectType = GetString(parameters, "objectType");
            int    levelIndex = GetInt(parameters, "levelIndex", 0);

            Log.Info($"[Sesión {session.SessionId}] Atributos de '{objectType}:{name}' nivel {levelIndex}.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var trn = FindObject(model, name, objectType) as Artech.Genexus.Common.Objects.Transaction;
                if (trn == null)
                    return ToolResult.Fail($"Transaction '{name}' no encontrada en la KB.");

                var levels = trn.Structure.GetLevels().ToList();
                if (levelIndex >= levels.Count)
                    return ToolResult.Fail($"Nivel {levelIndex} no existe. Total niveles: {levels.Count}.");

                var level = levels[levelIndex];
                var table = level.AssociatedTable;

                // Obtener atributos desde la TableStructure de la tabla asociada
                // (tabla = fuente real de atributos con info PK/FK)
                var attributes = new List<object>();
                if (table != null)
                {
                    // Cruzar table.TableStructure.Attributes (PK/FK desde TableAttributeInfo)
                    // con level.Attributes (IsForeignKey desde TransactionAttribute)
                    // Build un mapa de IsForeignKey por nombre de atributo
                    var fkByName = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    foreach (TransactionAttribute ta in level.Attributes)
                    {
                        fkByName[ta.Attribute.Name] = ta.IsForeignKey;
                    }

                    foreach (var ta in table.TableStructure.Attributes)
                    {
                        var attr = ta.Attribute;
                        if (attr == null) continue;
                        fkByName.TryGetValue(attr.Name, out var isFk);
                        attributes.Add(new
                        {
                            name         = attr.Name,
                            type         = attr.Type.ToString(),
                            length       = attr.Length,
                            decimals     = attr.Decimals,
                            isPrimaryKey = ta.IsKey,
                            isForeignKey = isFk,
                            description  = attr.Description
                        });
                    }
                }
                else
                {
                    // Fallback: level.Attributes (TransactionAttribute) tiene IsKey, IsForeignKey, Type, Length, Decimals
                    // vs level.Structure.GetAttributes() que devuelve solo Attribute sin info de PK/FK
                    foreach (TransactionAttribute attr in level.Attributes)
                    {
                        attributes.Add(new
                        {
                            name         = attr.Name,
                            type         = attr.Attribute.Type.ToString(),
                            length       = attr.Attribute.Length,
                            decimals     = attr.Attribute.Decimals,
                            isPrimaryKey = attr.IsKey,
                            isForeignKey = attr.IsForeignKey,
                            description  = attr.Attribute.Description
                        });
                    }
                    Log.Warn($"[Sesión {session.SessionId}] Fallback level.Attributes para '{name}' nivel {levelIndex} — sin tabla asociada.");
                }

                return ToolResult.Ok(new
                {
                    transactionName = name,
                    levelIndex,
                    totalLevels = levels.Count,
                    levelTable  = table?.Name,
                    count       = attributes.Count,
                    attributes
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_transaction_attributes de '{name}'.", ex);
                throw;
            }
        }
    }
}
