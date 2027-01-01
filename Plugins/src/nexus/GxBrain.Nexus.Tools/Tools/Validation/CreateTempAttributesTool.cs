using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Domains;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxBrain.Nexus.Tools.Tools.Transaction;
using Artech.Genexus.Common;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;

namespace GxBrain.Nexus.Tools.Tools.Validation
{
    /// <summary>
    /// TOOL INTERNA (oculta al LLM): graba con nombre temporal los atributos nuevos que comparten varios
    /// objetos del plan (supertipos de un SubType Group, claves referenciadas por otra Transaction), para
    /// validar esas Transactions en memoria. Los borra el DryRun. Un atributo que ya existe con su nombre
    /// real no se crea.
    /// </summary>
    public class CreateTempAttributesTool : KbToolBase
    {
        public override string Name => DryRunSupport.CreateTempAttributes;
        public override bool IsReadOnly => false;
        public override bool RequiresDiffApproval => false;

        public override string Description => "INTERNA. Graba atributos temporales para validar el plan.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("items", "array", "Atributos a grabar"));

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            var items = parameters["items"] as IList<TemporaryAttributeSpec>;
            var model = GetCurrentModel();
            if (items == null || model == null) return ToolResult.Fail("Sin KB activa o sin atributos.");

            var perf = new PerfSteps(Log, Name, $"{items.Count} atributo(s)");
            var created = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var saved = new List<GxAttribute>();
            foreach (var item in items)
            {
                try
                {
                    if (FindAttribute(model, item.Name) != null) continue;
                    var error = ValidateNameLength(item.Name, "atributo", model, SignificantAttributeNameLengthProperty)
                        ?? ValidateDescriptionLength(item.Description, $"atributo '{item.Name}'");
                    if (error != null) return ToolResult.Fail(error);

                    // Residuo de una corrida anterior.
                    FindAttribute(model, item.TempName)?.Delete();

                    var attr = GxAttribute.Create(model);
                    attr.Name = item.TempName;
                    attr.Description = item.Description ?? $"Atributo {item.Name}";
                    if (item.DataType != null)
                    {
                        var type = InMemoryObjectBuilder.MapDataType(item.DataType);
                        if (type == null) return ToolResult.Fail($"Tipo de dato desconocido: '{item.DataType}'.");
                        attr.Type = type.Value;
                    }
                    if (item.Length > 0) attr.Length = item.Length;
                    if (item.Decimals > 0) attr.Decimals = item.Decimals;
                    if (item.Autonumber != null)
                    {
                        if (item.Autonumber.Value && AutonumberRule.Check(attr.Name, item.IsKey,
                                attr.Type == eDBType.NUMERIC, attr.Decimals) != null)
                            return ToolResult.Fail($"La autonumeración no aplica a '{item.Name}'.");
                        attr.SetPropertyValue(AutonumberRule.PropertyName, item.Autonumber.Value);
                    }
                    attr.Save();
                    saved.Add(attr);
                    var reread = (GxAttribute)Reread(model, attr);
                    var diff = new ReadBackDiff().Note(DataTypeWriter.Verify(reread, new DataTypeSpec
                    {
                        Type = item.DataType == null ? (eDBType?)null : attr.Type,
                        Length = item.Length > 0 ? item.Length : (int?)null,
                        Decimals = item.Decimals > 0 ? item.Decimals : (int?)null
                    }, null));
                    if (item.Autonumber != null)
                        diff.Add("autonumeración", item.Autonumber.Value,
                            reread.GetPropertyValue<bool>(AutonumberRule.PropertyName));
                    if (diff.Result != null)
                        return ReadBackFailed($"el atributo temporal de '{item.Name}'", diff.Result, () => Delete(saved));
                    created[item.Name] = item.TempName;
                }
                catch (Exception ex)
                {
                    Log.Warn($"No se pudo grabar el atributo temporal de '{item.Name}': {ex.Message}");
                    return ToolResult.Fail(ex.Message);
                }
            }
            perf.Lap("save");
            return ToolResult.Ok(created);
        }

        // Si la llamada falla no devuelve los nombres grabados: nadie más los borraría.
        private void Delete(IEnumerable<GxAttribute> attributes)
        {
            Exception failure = null;
            foreach (var attribute in attributes)
            {
                try { attribute.Delete(); }
                catch (Exception ex)
                {
                    Log.Warn($"No se pudo borrar el atributo temporal '{attribute.Name}': {ex.Message}");
                    failure = ex;
                }
            }
            if (failure != null) throw new InvalidOperationException("Quedaron atributos temporales sin borrar.", failure);
        }
    }
}
