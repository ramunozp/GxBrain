using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Navigation
{
    public class FindAttributeUsageTool : KbToolBase
    {
        public override string Name => "find_attribute_usage";

        public override string Description =>
            "Dado un nombre de atributo, devuelve a qué tablas y Transactions pertenece. " +
            "Úsala para determinar la tabla base de un For Each, resolver navegación entre " +
            "atributos y tablas, o encontrar qué Transaction contiene un atributo específico. " +
            "Si el atributo pertenece a múltiples Transactions, devuelve todas.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("attributeName", "string", "Nombre exacto del atributo a buscar en las Transactions de la KB.")
        );

        public override bool IsReadOnly => true;

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string attrName = GetString(parameters, "attributeName");

            Log.Info($"[Sesión {session.SessionId}] Buscando tablas que contienen el atributo '{attrName}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var usage = new List<object>();
                var unreadable = new List<string>();

                foreach (var obj in model.Objects.GetAll().Where(o => !GxBrain.Core.Tools.InternalObjectNames.IsInternal(o.Name)))
                {
                    if (!(obj is Artech.Genexus.Common.Objects.Transaction trn)) continue;

                    try
                    {
                        var levels = trn.Structure?.GetLevels();
                        if (levels == null) continue;

                        foreach (var level in levels)
                        {
                            var table = level.AssociatedTable;
                            foreach (var ta in level.Attributes)
                            {
                                if (string.Equals(ta.Attribute?.Name, attrName, StringComparison.OrdinalIgnoreCase))
                                {
                                    usage.Add(new
                                    {
                                        transaction = trn.Name,
                                        table = table?.Name ?? trn.Name,
                                        levelIndex = levels.ToList().IndexOf(level),
                                        isKey = ta.IsKey,
                                        isForeignKey = ta.IsForeignKey,
                                        isNullable = ta.IsNullable
                                    });
                                    goto NextTransaction;
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"find_attribute_usage: no se pudo leer la estructura de '{trn.Name}': {ex.Message}");
                        unreadable.Add(trn.Name);
                    }
                    NextTransaction:;
                }

                return ToolResult.Ok(new
                {
                    attributeName = attrName,
                    foundAt = usage,
                    // Si no es null, el resultado puede estar incompleto.
                    unreadableTransactions = unreadable.Count == 0 ? null : unreadable
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en find_attribute_usage para '{attrName}'.", ex);
                throw;
            }
        }
    }
}
