using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    // Contraparte de AddTransactionAttributeTool. Existe específicamente para el rollback de
    // "dependencias reales" (ver DryRunEngine.TryValidateAndCommitRealDependency /
    // GxBrainCoordinator.RollbackPendingRealDependencyCommits): un atributo nuevo que se comprometió
    // contra la KB real durante una validación, pero el plan completo terminó no validando / el
    // usuario rechazó — hay que revertirlo. Bug real, reproducido 2026-07-19: intentar borrar el
    // Attribute global directo (sin sacarlo antes de la estructura de la Transaction) falla siempre
    // con "Object(s) could not be deleted" — sigue "en uso" mientras la Transaction lo referencia.
    public class RemoveTransactionAttributeTool : KbToolBase
    {
        private static readonly List<string> _applicable = new List<string> { "Transaction", "BC" };

        public override string Name => "remove_transaction_attribute";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Saca un atributo de la estructura de una Transaction/BC (busca en todos los niveles) y, " +
            "si 'deleteGlobal'=true, borra también el objeto Atributo global. Uso interno: revertir un " +
            "add_transaction_attribute que no debía quedar (rollback de plan rechazado/fallido). " +
            "Idempotente: si el atributo no está en ningún nivel, no falla (removed=false).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",    "string", "Nombre de la Transaction"),
            Required("objectType",    "string", "Transaction o BC", new List<string> { "Transaction", "BC" }),
            Required("attributeName", "string", "Nombre del atributo a sacar"),
            Optional("deleteGlobal",  "boolean", "Si true, también borra el objeto Atributo global (solo si quedó sin uso).", false)
        );

        public override IReadOnlyList<string> ApplicableTypes => _applicable;
        public override string RequiredPart => GxPart.Table;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name        = GetString(parameters, "objectName");
            string objType      = GetString(parameters, "objectType");
            string attrName     = GetString(parameters, "attributeName");
            bool   deleteGlobal = GetBool(parameters, "deleteGlobal");

            Log.Info($"[Sesión {session.SessionId}] Sacando atributo '{attrName}' de '{objType}:{name}' (deleteGlobal={deleteGlobal}).");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var trn = FindObject(model, name, objType) as Artech.Genexus.Common.Objects.Transaction;
                if (trn == null)
                    return ToolResult.Fail($"Transaction '{name}' no encontrada en la KB.");

                bool removed = false;
                foreach (var level in trn.Structure.GetLevels())
                {
                    var trnAttr = level.GetAttribute(attrName);
                    if (trnAttr == null) continue;
                    try
                    {
                        level.Attributes.Remove(trnAttr);
                        removed = true;
                    }
                    catch (NotSupportedException)
                    {
                        return ToolResult.Fail(
                            $"No se puede remover '{attrName}' de '{name}' — el atributo es parte de la " +
                            "estructura interna de GeneXus (posiblemente la clave primaria automática). " +
                            "Las PKs automáticas (<TransactionName>Id) son inmutables. Quita esta acción del plan.");
                    }
                }

                if (removed)
                {
                    trn.Save();
                    Log.Info($"Atributo '{attrName}' sacado de la estructura de '{name}'.");
                }
                else
                {
                    Log.Info($"Atributo '{attrName}' no estaba en ningún nivel de '{name}' — nada que sacar.");
                }

                bool globalDeleted = false;
                if (deleteGlobal)
                {
                    try
                    {
                        var attr = Artech.Genexus.Common.Objects.Attribute.GetAll(model)
                            .FirstOrDefault(a => string.Equals(a.Name, attrName, StringComparison.OrdinalIgnoreCase));
                        if (attr != null)
                        {
                            attr.Delete();
                            globalDeleted = true;
                            Log.Info($"Atributo global '{attrName}' borrado.");
                        }
                    }
                    catch (Exception ex)
                    {
                        // Best-effort: si sigue en uso en OTRO lado (otra Transaction, un SDT, etc.), no es
                        // grave para el rollback — el atributo ya no está en la Transaction que nos importaba.
                        Log.Warn($"No se pudo borrar el atributo global '{attrName}' (puede seguir en uso en otro lado): {ex.Message}");
                    }
                }

                return ToolResult.Ok(new { attributeName = attrName, objectName = name, removed, globalDeleted });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en remove_transaction_attribute '{attrName}' en '{name}'.", ex);
                throw;
            }
        }
    }
}
