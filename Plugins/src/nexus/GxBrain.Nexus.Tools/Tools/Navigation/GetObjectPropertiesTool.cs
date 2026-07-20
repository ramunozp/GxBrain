using System;
using System.Collections.Generic;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Navigation
{
    public class GetObjectPropertiesTool : KbToolBase
    {
        public override string Name => "get_object_properties";

        public override string Description =>
            "Obtiene las propiedades de un objeto GeneXus: descripción, nivel de seguridad, " +
            "Business Component flag, módulo, y otras propiedades específicas del tipo.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName", "string", "Nombre del objeto"),
            Optional("objectType", "string", "Tipo del objeto GeneXus. Si se omite, se auto-detecta.", null)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");

            Log.Info($"[Sesión {session.SessionId}] Obteniendo propiedades de '{type}:{name}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var obj = FindObject(model, name, type);
                if (obj == null)
                {
                    var typeHint = string.IsNullOrWhiteSpace(type) ? string.Empty : $" ({type})";
                    return ToolResult.Fail($"Objeto '{name}'{typeHint} no encontrado en la KB.");
                }
                if (string.IsNullOrWhiteSpace(type))
                    type = obj.TypeDescriptor?.Name ?? obj.Type.ToString();

                var props = new Dictionary<string, object>
                {
                    ["name"]        = obj.Name,
                    ["type"]        = obj.TypeDescriptor?.Name ?? type,
                    ["description"] = obj.Description,
                    ["module"]      = obj.Module?.Name
                };

                // Propiedades opcionales — pueden no existir en todos los tipos
                TryAddProperty(obj, props, "SecurityLevel");
                TryAddProperty(obj, props, "GenerateObject");
                TryAddProperty(obj, props, "idISBUSINESSCOMPONENT");
                TryAddProperty(obj, props, "isMain");

                // Dump COMPLETO de propiedades (obj.Properties = IEnumerable<Property>): nombre,
                // valor, tipo y si es default. Sirve para descubrir props no obvias (ej. master page).
                var all = new List<object>();
                try
                {
                    foreach (var p in obj.Properties)
                    {
                        object val = null;
                        try { val = p.Value; }
                        catch (Exception exVal) { Log.Warn($"No se pudo leer el valor de la propiedad '{p.Name}': {exVal.Message}"); }
                        all.Add(new
                        {
                            name = p.Name,
                            value = val?.ToString(),
                            valueType = val?.GetType().FullName,
                            isDefault = p.IsDefault
                        });
                    }
                }
                catch (Exception exAll) { Log.Warn($"No se pudo enumerar Properties: {exAll.Message}"); }
                props["allProperties"] = all;

                return ToolResult.Ok(props);
            }
            catch (Exception ex)
            {
                Log.Error($"Error en get_object_properties para '{type}:{name}'.", ex);
                throw;
            }
        }

        private static void TryAddProperty(Artech.Architecture.Common.Objects.KBObject obj,
            Dictionary<string, object> props, string propertyName)
        {
            try
            {
                var val = obj.GetPropertyValue(propertyName);
                if (val != null)
                    props[propertyName] = val.ToString();
            }
            catch
            {
                // Propiedad no disponible para este tipo — se omite
            }
        }
    }
}
