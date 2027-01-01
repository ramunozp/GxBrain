using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Genexus.Common.Parts;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;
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

        // Deshacer: quita las condiciones y atributos que define la llamada (los más nuevos de cada tipo).
        // Si el nivel raíz no existía, queda vacío (sin condiciones ni atributos).
        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            var model = GetCurrentModel();
            var part = model == null ? null : FindObject(model, name, "DataSelector")?.Parts.Get<DataSelectorStructurePart>();
            if (part == null) return null;
            int conditions = part.Root?.Conditions.Count() ?? 0;
            int definedBy = part.Root?.DefinedByAttributes.Count() ?? 0;

            return new UndoState(() =>
            {
                var current = FindObject(GetCurrentModel(), name, "DataSelector");
                var currentPart = current?.Parts.Get<DataSelectorStructurePart>();
                if (currentPart == null) return ToolResult.Fail($"DataSelector '{name}' no encontrado: no se repuso.");
                var root = currentPart.Root;
                if (root == null) return ToolResult.Ok(new { objectName = name, removedConditions = 0 });

                var extraConditions = UndoSurplus.Newest(root.Conditions.ToList(),
                    UndoSurplus.Added(conditions, root.Conditions.Count()));
                var extraDefined = UndoSurplus.Newest(root.DefinedByAttributes.ToList(),
                    UndoSurplus.Added(definedBy, root.DefinedByAttributes.Count()));
                foreach (var item in extraConditions) root.Items.Remove(item);
                foreach (var item in extraDefined) root.Items.Remove(item);
                if (extraConditions.Count + extraDefined.Count > 0) current.Save();
                return ToolResult.Ok(new { objectName = name, removedConditions = extraConditions.Count,
                    removedDefinedBy = extraDefined.Count });
            });
        }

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
                    var attr = FindAttribute(model, definedBy);
                    if (attr != null)
                    {
                        root.AddDefinedByAttribute(attr);
                        definedApplied = true;
                    }
                }

                int before = root.Conditions.Count();
                var added = root.AddCondition(condition);
                obj.Save();
                var savedCount = Reread(model, obj).Parts.Get<DataSelectorStructurePart>()?.Root.Conditions.Count();
                var diff = new ReadBackDiff().Add("cantidad de condiciones", before + 1, savedCount).Result;
                if (diff != null)
                    return ReadBackFailed($"la condición del DataSelector '{name}'", diff,
                        () => { root.Items.Remove(added); obj.Save(); });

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
