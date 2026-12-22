using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Packages.Patterns.Definition;
using Artech.Packages.Patterns.Engine;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    public class GetInstanceForGeneratedObjectTool : KbToolBase
    {
        public override string Name => "get_instance_for_generated_object";

        public override string Description =>
            "Indica si un objeto fue GENERADO por un patrón (WorkWithPlus, WorkWith...) y de qué instancia/padre " +
            "proviene (ej. WWCliente -> instancia WorkWithPlusCliente del padre Cliente). Devuelve además las Parts " +
            "legibles del objeto con la tool que las lee. Úsala ANTES de editar un objeto cuyo nombre sugiera que " +
            "es generado (WW*, View*, Prompt*...): los cambios se pierden al re-aplicar el patrón. SOLO LECTURA.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto a consultar."),
            Optional("objectType", "string", "Tipo del objeto (opcional).")
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");

            Log.Info($"[Sesión {session.SessionId}] ¿'{name}' es objeto generado por un patrón?");
            try
            {
                var model = GetCurrentModel();
                if (model == null) return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var access = new PatternAccess();
                var candidates = access.FindObjectsByName(model, name, type).ToList();
                if (candidates.Count == 0)
                    return ToolResult.Fail($"Objeto '{name}' no encontrado en la KB.");

                foreach (var obj in candidates)
                {
                    PatternDefinition def = null;
                    bool isInstanceObject = false;
                    try { isInstanceObject = InstanceManager.IsInstanceObject(obj, out def); }
                    catch (Exception ex)
                    {
                        Log.Warn($"[Patterns][H1] InstanceManager.IsInstanceObject('{obj.Name}') falló: {ex.Message}");
                    }

                    Artech.Packages.Patterns.Objects.PatternInstance inst = null;
                    try { inst = InstanceManager.GetInstance(obj); }
                    catch (Exception ex)
                    {
                        Log.Warn($"[Patterns][H1] InstanceManager.GetInstance('{obj.Name}') falló: {ex.Message}");
                    }
                    Log.Info($"[Patterns][H1] '{obj.Name}' ({PatternAccess.TypeName(obj)}): IsInstanceObject={isInstanceObject}, " +
                             $"definición='{def?.Name}', GetInstance='{inst?.Name}'.");

                    if (!isInstanceObject && inst == null) continue;

                    var parent = inst?.KBObject;
                    var templates = PatternAccess.GetTemplates(def ?? inst?.Definition);
                    var settingsTemplates = access.GetSettingsTemplates(model, def ?? inst?.Definition, templates);
                    var described = GeneratedObjectInfo.Describe(obj, parent?.Name, templates, true, settingsTemplates);

                    return ToolResult.Ok(new
                    {
                        isPatternObject = true,
                        pattern = (def ?? inst?.Definition)?.Name,
                        instance = inst?.Name,
                        parent = parent?.Name,
                        parentType = PatternAccess.TypeName(parent),
                        obj = described,
                        howToReadInstance = inst == null ? null :
                            $"get_pattern_instance objectName='{parent?.Name}' patternName='{(def ?? inst.Definition)?.Name}'",
                        warning = "Objeto generado: los cambios se pierden al re-aplicar el patrón; edita la instancia " +
                                  "o solo los eventos/reglas que el patrón permite personalizar."
                    });
                }

                return ToolResult.Ok(new
                {
                    isPatternObject = false,
                    objectName = name,
                    objectType = PatternAccess.TypeName(candidates[0])
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_instance_for_generated_object '{name}'.", ex);
                throw;
            }
        }
    }
}
