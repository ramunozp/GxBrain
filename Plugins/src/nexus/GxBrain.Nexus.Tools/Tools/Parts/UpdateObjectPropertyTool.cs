using System;
using System.Collections.Generic;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common.CustomTypes;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Domains;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class UpdateObjectPropertyTool : KbToolBase
    {
        public override string Name => "update_object_property";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Actualiza una propiedad de un objeto GeneXus. " +
            "Propiedades comunes: Description, SecurityLevel, BusinessComponent (Transaction), " +
            "CallProtocol, MasterPage y Theme (WebPanel). En Domain y Attribute: DataType ('VarChar(3)', 'Numeric(12.2)'), " +
            "Length, Decimals, Signed y en Domain EnumValues (JSON [{name,value,description}] o 'Valor:Descripcion, ...'). " +
            "En Attribute: Domain (nombre del dominio, con o sin módulo) y Formula. " +
            "Un nombre que el objeto no define se rechaza, y si el valor no queda guardado devuelve error. " +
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

        // Instancia leída de nuevo del modelo; si el SDK no la devuelve, la misma.
        private static KBObject Reload(KBModel model, KBObject obj) => model.Objects.Get(obj.Key) ?? obj;

        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name  = GetString(parameters, "objectName");
            string type  = GetString(parameters, "objectType");
            string prop  = GetString(parameters, "propertyName");
            var model = GetCurrentModel();
            var obj = model == null ? null : FindObject(model, name, type);
            var restore = obj == null ? null : PropertyUndo.Capture(obj, prop);
            if (restore == null) return null;

            return new UndoState(() =>
            {
                var current = FindObject(GetCurrentModel(), name, type);
                if (current == null) return ToolResult.Fail($"Objeto '{name}' no encontrado: no se repuso '{prop}'.");
                var error = restore(current);
                return error == null
                    ? ToolResult.Ok(new { objectName = name, propertyName = prop, restored = true })
                    : ToolResult.Fail($"No se repuso '{prop}' en '{name}': {error}");
            });
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name  = GetString(parameters, "objectName");
            string type  = GetString(parameters, "objectType");
            string prop  = GetString(parameters, "propertyName");
            string value = GetString(parameters, "propertyValue");
            // Interno (validación del plan): comprueba todo lo que comprobaría la escritura, sin escribir.
            bool validateOnly = GetBool(parameters, "validateOnly", false);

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

                if (DataTypeWriter.Supports(obj) && DataTypeProperties.IsDataTypeProperty(prop))
                    return DataTypeProperties.Update(obj, () => Reload(model, obj), prop, value, $"{type}:{name}",
                        validateOnly);

                if (AttributeProperties.Handles(obj, prop))
                    return AttributeProperties.Update(model, obj, () => Reload(model, obj), prop, value,
                        $"{type}:{name}", validateOnly);

                string savedProperty;
                object expected;
                // Description se setea directamente; otras propiedades via SetPropertyValue
                if (prop.Equals("Description", StringComparison.OrdinalIgnoreCase))
                {
                    var descLenError = ValidateDescriptionLength(value, $"'{name}'");
                    if (descLenError != null)
                        return ToolResult.Fail(descLenError);
                    if (validateOnly) return ToolResult.Ok(new { objectName = name, propertyName = prop, newValue = value });
                    obj.Description = value;
                    savedProperty = null;
                    expected = value;
                }
                else
                {
                    // El SDK guarda sin error cualquier nombre en la bolsa de propiedades: validar antes.
                    var propName = PropertyNameResolver.Resolve(prop, obj.ContainsPropertyDefinition);
                    if (propName == null)
                        return ToolResult.Fail(PropertyNameResolver.UnknownMessage(prop, $"{type}:{name}", obj.Order));

                    object current = obj.GetPropertyValue(propName);
                    var refType = current?.GetType() ?? obj.GetPropertyDefinition(propName)?.PropertyType;
                    object typedValue;
                    // Las referencias a objeto esperan el tipo propio de cada propiedad, no un string.
                    if (refType == typeof(WebPanelReference))
                    {
                        var panel = FindObject(model, value, "WebPanel") as WebPanel;
                        if (panel == null)
                            return ToolResult.Fail($"WebPanel '{value}' (referencia para '{prop}') no encontrado en la KB.");
                        typedValue = new WebPanelReference(panel);
                    }
                    else if (refType != null && typeof(KBObjectReference).IsAssignableFrom(refType))
                    {
                        var target = FindObject(model, value, null);
                        if (target == null)
                            return ToolResult.Fail($"Objeto '{value}' (referencia para '{prop}') no encontrado en la KB.");
                        typedValue = refType == typeof(KBObjectReference)
                            ? new KBObjectReference(target)
                            : Activator.CreateInstance(refType, target);
                    }
                    else
                    {
                        // Propiedad de lista: el texto (nombre visible o número) se convierte al valor interno ANTES de
                        // guardar. Si se escribe el texto tal cual, GeneXus lo descarta sin error.
                        // Bool sigue por CoerceValue; en una propiedad de texto la lista es solo de sugerencias.
                        var choices = refType == typeof(bool) || refType == typeof(string)
                            ? new PropertyChoiceResolver.Choice[0]
                            : PropertyStandardValues.ChoicesOf(obj, propName);
                        if (choices.Count == 0 || !PropertyChoiceResolver.TryResolve(value, choices, out typedValue))
                        {
                            // SetPropertyValue no acepta string cuando la propiedad es bool/int → "Specified cast".
                            typedValue = CoerceValue(current, value);
                            // Con lista, un texto que no es del tipo de la propiedad no se guardaría.
                            if (choices.Count > 0 && typedValue is string)
                                return ToolResult.Fail(PropertyChoiceResolver.InvalidMessage(prop, value, choices));
                        }
                    }
                    if (current is bool && !(typedValue is bool))
                        return ToolResult.Fail($"No se cambió '{prop}' en '{type}:{name}': '{value}' no es True ni False.");
                    if (validateOnly) return ToolResult.Ok(new { objectName = name, propertyName = prop, newValue = value });
                    obj.SetPropertyValue(propName, typedValue);
                    savedProperty = propName;
                    expected = typedValue;
                }

                obj.Save();

                // El SDK guarda sin error valores que luego descarta: releer antes de dar el éxito.
                var reloaded = Reload(model, obj);
                var actual = savedProperty == null ? reloaded.Description : reloaded.GetPropertyValue(savedProperty);
                // Valor interno contra valor interno: en listas, lo pedido ya se convirtió antes de guardar.
                bool saved = PropertyReadBack.Matches(expected, actual);
                if (!saved)
                {
                    var message = PropertyReadBack.FailMessage(prop, $"{type}:{name}", $"se pidió '{value}' y quedó '{actual}'");
                    Log.Warn($"[update_object_property] {message}");
                    return ToolResult.Fail(message);
                }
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
