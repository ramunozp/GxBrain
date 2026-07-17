using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;

namespace GxBrain.Nexus.Tools.Tools.UiTools
{
    /// <summary>
    /// #26 — Agrega una condición a un DataSelector. Las condiciones NO van por RulesPart:
    /// viven en DataSelectorStructurePart.Root (DataSelectorLevel). API real 18.15.13 (reflexión):
    /// root.AddCondition(string) y root.AddDefinedByAttribute(Attribute).
    /// </summary>
    public class AddDataSelectorConditionTool : KbToolBase
    {
        public override string Name => "add_dataselector_condition";
        public override bool IsReadOnly => false;
        public override IReadOnlyList<string> ApplicableTypes => new List<string> { "DataSelector" };

        public override string Description =>
            "Agrega una condición a un DataSelector (DataSelectorStructurePart.Root.AddCondition). " +
            "Opcionalmente define la tabla base con un atributo (AddDefinedByAttribute).";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del DataSelector"),
            Required("condition",  "string", "Condición GeneXus. Ej: GxTest_TransactionId > 0"),
            Optional("definedByAttribute", "string",
                "Atributo que define la tabla base del DataSelector (ej: GxTest_TransactionId)")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name      = GetString(parameters, "objectName");
            string condition = GetString(parameters, "condition");
            string definedBy = GetString(parameters, "definedByAttribute");

            Log.Info($"[Sesión {session.SessionId}] add_dataselector_condition '{name}': {condition}");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, "DataSelector");
                if (obj == null)
                    return ToolResult.Fail($"DataSelector '{name}' no encontrado en la KB.");

                var part = obj.Parts.Get<DataSelectorStructurePart>();
                if (part == null)
                    return ToolResult.Fail($"DataSelector '{name}' sin DataSelectorStructurePart.");

                var root = part.Root;
                if (root == null)
                {
                    root = new DataSelectorLevel(part);
                    part.Root = root;
                }

                bool definedApplied = false;
                if (!string.IsNullOrWhiteSpace(definedBy))
                {
                    var attr = GxAttribute.GetAll(model)
                        .FirstOrDefault(a => string.Equals(a.Name, definedBy, StringComparison.OrdinalIgnoreCase));
                    if (attr != null)
                    {
                        root.AddDefinedByAttribute(attr);
                        definedApplied = true;
                    }
                }

                root.AddCondition(condition);
                obj.Save();

                Log.Info($"Condición agregada a DataSelector '{name}'. definedBy='{definedBy}' aplicado={definedApplied}.");
                return ToolResult.Ok(new
                {
                    objectName        = name,
                    condition,
                    definedByAttribute = definedBy,
                    definedApplied
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_dataselector_condition '{name}'. Condición intentada: '{condition}' definedByAttribute='{definedBy}'.", ex);
                return ToolResult.Fail(BuildSaveError($"guardar condición en DataSelector '{name}'", ex));
            }
        }
    }
}
