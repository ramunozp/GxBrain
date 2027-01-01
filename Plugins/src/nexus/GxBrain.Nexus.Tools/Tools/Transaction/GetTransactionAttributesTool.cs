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
            "nombre, tipo de dato, longitud, decimales, isPrimaryKey, isForeignKey, isInferred (true = GeneXus lo " +
            "infiere: NO es columna de la tabla del nivel), nullable (Yes/No/Compatible), isFormula e isRedundant. " +
            "El campo 'summary' cuenta almacenados e inferidos. Solo aplica a Transaction y BC.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre de la Transaction o BC"),
            Required("objectType", "string", "Transaction o BC",
                new List<string> { "Transaction", "BC" }),
            Optional("levelIndex", "integer", "Índice de nivel (0 = nivel raíz). Por defecto: 0.", 0),
            Optional("fromStructure", "boolean", "Uso interno (validación del plan), no lo uses.", false)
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
                // fromStructure (uso interno del DryRun): la tabla no lista los inferidos ni las claves foráneas
                // que normaliza en otra tabla, y en un subnivel antepone la clave del padre.
                var table = GetBool(parameters, "fromStructure") ? null : level.AssociatedTable;

                // Con tabla: sus atributos, más los del nivel que la tabla no liste (inferidos, fórmulas).
                // Sin tabla (o fromStructure): los del nivel.
                var attributes = new List<object>();
                var storages = new List<AttributeStorage>();
                // Sin tabla asociada el SDK no calcula inferidos: se informa como desconocido.
                bool knowsInferred = level.AssociatedTable != null;

                void Add(Artech.Genexus.Common.Objects.Attribute attr, string attrName, bool isKey, bool isFk,
                    bool? isInferred, bool isRedundant, TableAttribute.IsNullableValue nullable)
                {
                    var storage = new AttributeStorage
                    {
                        IsInferred = isInferred, IsFormula = attr.Formula != null, IsRedundant = isRedundant
                    };
                    storages.Add(storage);
                    attributes.Add(new
                    {
                        name         = attrName,
                        type         = attr.Type.ToString(),
                        length       = attr.Length,
                        decimals     = attr.Decimals,
                        isPrimaryKey = isKey,
                        isForeignKey = isFk,
                        isInferred   = storage.IsInferred,
                        nullable     = AttributeStorage.NullableText(nullable.ToString()),
                        isFormula    = storage.IsFormula,
                        isRedundant  = storage.IsRedundant,
                        description  = attr.Description
                    });
                }

                void AddFromLevel(TransactionAttribute ta) =>
                    Add(ta.Attribute, ta.Name, ta.IsKey, ta.IsForeignKey,
                        knowsInferred ? ta.IsInferred : (bool?)null, ta.IsRedundant, ta.IsNullable);

                if (table != null)
                {
                    var pending = new Dictionary<string, TransactionAttribute>(StringComparer.OrdinalIgnoreCase);
                    foreach (TransactionAttribute ta in level.Attributes)
                        pending[ta.Attribute.Name] = ta;

                    foreach (var column in table.TableStructure.Attributes)
                    {
                        var attr = column.Attribute;
                        if (attr == null) continue;
                        if (pending.TryGetValue(attr.Name, out var ta))
                        {
                            pending.Remove(attr.Name);
                            Add(attr, attr.Name, column.IsKey, ta.IsForeignKey,
                                ta.IsInferred, ta.IsRedundant, ta.IsNullable);
                        }
                        else
                        {
                            // Columna que no está en este nivel (p. ej. aportada por una Transaction paralela).
                            Add(attr, attr.Name, column.IsKey, false,
                                column.IsExternalRedundant, column.IsRedundant, column.IsNullable);
                        }
                    }

                    foreach (TransactionAttribute ta in level.Attributes)
                        if (pending.ContainsKey(ta.Attribute.Name)) AddFromLevel(ta);
                }
                else
                {
                    foreach (TransactionAttribute ta in level.Attributes)
                        AddFromLevel(ta);
                    Log.Debug($"[Sesión {session.SessionId}] level.Attributes para '{name}' nivel {levelIndex}.");
                }

                return ToolResult.Ok(new
                {
                    transactionName = name,
                    levelIndex,
                    totalLevels = levels.Count,
                    levelTable  = table?.Name,
                    count       = attributes.Count,
                    summary     = AttributeStorage.Summary(storages),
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
