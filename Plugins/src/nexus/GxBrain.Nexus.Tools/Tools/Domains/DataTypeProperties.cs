using System;
using System.Collections.Generic;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Parts;

namespace GxBrain.Nexus.Tools.Tools.Domains
{
    /// <summary>update_object_property para las propiedades de tipo de dato de un Domain o Attribute.</summary>
    public static class DataTypeProperties
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(DataTypeProperties));

        // Nombres con los que se piden, incluidos los del IDE y los internos del SDK.
        private static readonly IReadOnlyDictionary<string, string> Names =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "DataType", "dataType" }, { "Data Type", "dataType" }, { "Type", "dataType" }, { "ATTCUSTOMTYPE", "dataType" },
                { "Length", "length" }, { "Decimals", "decimals" }, { "Signed", "signed" },
                { "EnumValues", "enumValues" }, { "IDEnumDefinedValues", "enumValues" }
            };

        public static bool IsDataTypeProperty(string property) => property != null && Names.ContainsKey(property);

        public static ToolResult Update(KBObject obj, Func<KBObject> reload, string property, string value, string label,
            bool validateOnly = false)
        {
            var key = Names[property];
            var spec = new DataTypeSpec();
            List<EnumValueSpec> values = null;
            var error = key == "enumValues"
                ? EnumValueSpec.TryParse(value, out values)
                : DataTypeSpec.TryParse(key == "dataType" ? value : null, key == "length" ? value : null,
                    key == "decimals" ? value : null, key == "signed" ? value : null, out spec);
            if (error == null && spec.IsEmpty && values == null)
                error = $"Falta el valor de '{property}'.";
            if (error == null && validateOnly)
            {
                // Las mismas comprobaciones que hace Apply antes de tocar el objeto.
                if (values != null)
                {
                    var domain = obj as Domain;
                    error = domain == null
                        ? "Los valores enumerados solo se definen en un Domain."
                        : EnumValueSpec.Validate(values, domain.Type, domain.Length, domain.Decimals, domain.Signed);
                }
                if (error == null)
                    return ToolResult.Ok(new { objectName = obj.Name, propertyName = property, newValue = value });
            }
            error = error ?? DataTypeWriter.Apply(obj, spec, values);
            if (error != null)
                return ToolResult.Fail($"No se cambió '{property}' en '{label}': {error}");

            obj.Save();
            var diff = DataTypeWriter.Verify(reload(), spec, values);
            if (diff != null)
            {
                var message = PropertyReadBack.FailMessage(property, label, diff);
                Log.Warn($"[update_object_property] {message}");
                return ToolResult.Fail(message);
            }
            return ToolResult.Ok(new { objectName = obj.Name, propertyName = property, newValue = value });
        }
    }
}
