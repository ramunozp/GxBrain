using System;
using System.Collections.Generic;
using Artech.Architecture.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class UpdateObjectPropertyTool : KbToolBase
    {
        public override string Name => "update_object_property";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Actualiza una propiedad de un objeto GeneXus. " +
            "Propiedades comunes: Description, SecurityLevel, SecurityPermissions, " +
            "BusinessComponent (Transaction), CallProtocol (WebPanel/Panel). " +
            "No modifica el código fuente del objeto.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",    "string", "Nombre del objeto"),
            Optional("objectType",    "string", "Tipo del objeto. Si se omite, se auto-detecta.", null),
            Required("propertyName",  "string",
                "Nombre de la propiedad a actualizar (ej: Description, SecurityLevel, BusinessComponent)"),
            Required("propertyValue", "string",
                "Nuevo valor de la propiedad. Si propertyName es Description, maximo 256 caracteres " +
                "(limite de la columna OBJECT.obj_title en la KB) — si se supera, se rechaza con el " +
                "limite exacto en vez de truncarse.")
        );


        private static readonly GxLogger StaticLog = GxLogger.For(typeof(UpdateObjectPropertyTool));

        private static object CoerceValue(object current, string value)
        {
            if (current != null)
            {
                try
                {
                    var t = current.GetType();
                    if (t == typeof(bool))   return bool.Parse(value);
                    if (t == typeof(int))    return int.Parse(value);
                    if (t.IsEnum)            return Enum.Parse(t, value, ignoreCase: true);
                }
                catch (Exception ex) { StaticLog.Warn($"[CoerceValue] no se pudo coercionar '{value}' al tipo del valor actual, se infiere por valor: {ex.Message}."); }
            }

            // Fallback: inferir por valor cuando la propiedad actual es null o el cast falla
            if (bool.TryParse(value, out bool b)) return b;
            if (int.TryParse(value, out int  i))  return i;
            return value;
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name  = GetString(parameters, "objectName");
            string type  = GetString(parameters, "objectType");
            string prop  = GetString(parameters, "propertyName");
            string value = GetString(parameters, "propertyValue");

            Log.Info($"[Sesión {session.SessionId}] Actualizando '{prop}'='{value}' en '{type}:{name}'.");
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

                // Description se setea directamente; otras propiedades via SetPropertyValue
                if (prop.Equals("Description", StringComparison.OrdinalIgnoreCase))
                {
                    var descLenError = ValidateDescriptionLength(value, $"'{name}'");
                    if (descLenError != null)
                        return ToolResult.Fail(descLenError);
                    obj.Description = value;
                }
                else
                {
                    object current = obj.GetPropertyValue(prop);
                    object typedValue;
                    // Propiedades de referencia a objeto (ej: Theme/DSO) esperan KBObjectReference,
                    // no string. Resolver el nombre → objeto → referencia.
                    if (current is KBObjectReference)
                    {
                        var target = FindObject(model, value, null);
                        if (target == null)
                            return ToolResult.Fail($"Objeto '{value}' (referencia para '{prop}') no encontrado en la KB.");
                        typedValue = new KBObjectReference(target);
                    }
                    else
                    {
                        // Leer el tipo actual para convertir el string al tipo correcto.
                        // SetPropertyValue no acepta string cuando la propiedad es bool/int → "Specified cast".
                        typedValue = CoerceValue(current, value);
                    }
                    obj.SetPropertyValue(prop, typedValue);
                }

                obj.Save();
                return ToolResult.Ok(new { objectName = name, propertyName = prop, newValue = value });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en update_object_property '{prop}' en '{type}:{name}'. Valor intentado: '{value}'.", ex);
                return ToolResult.Fail(BuildSaveError($"actualizar propiedad '{prop}' en '{type}:{name}'", ex));
            }
        }
    }
}
