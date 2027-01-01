using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common.CustomTypes;
using Artech.Genexus.Common.Objects;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;

namespace GxBrain.Nexus.Tools.Tools.Domains
{
    /// <summary>
    /// Escribe el tipo de dato de un Domain o Attribute con la API tipada del SDK y relee lo guardado.
    /// El tipo real vive en ATTCUSTOMTYPE: SetPropertyValue("Type"/"DataType") no lo cambia.
    /// </summary>
    public static class DataTypeWriter
    {
        private const string EnumProperty = "IDEnumDefinedValues";

        public static bool Supports(KBObject obj) => obj is Domain || obj is GxAttribute;

        /// <summary>Aplica tipo y valores sin guardar. Devuelve el error de validación (sin tocar nada) o null.</summary>
        public static string Apply(KBObject obj, DataTypeSpec spec, IReadOnlyList<EnumValueSpec> values)
        {
            var domain = obj as Domain;
            if (values != null)
            {
                if (domain == null) return "Los valores enumerados solo se definen en un Domain.";
                var error = EnumValueSpec.Validate(values, spec.Type ?? domain.Type, spec.Length ?? domain.Length,
                    spec.Decimals ?? domain.Decimals, spec.Signed ?? domain.Signed);
                if (error != null) return error;
            }

            if (domain != null)
            {
                // El tipo va primero: largo, decimales y la validación de valores dependen de él.
                if (spec.Type != null) domain.Type = spec.Type.Value;
                if (spec.Length != null) domain.Length = spec.Length.Value;
                if (spec.Decimals != null) domain.Decimals = spec.Decimals.Value;
                if (spec.Signed != null) domain.Signed = spec.Signed.Value;
                if (values != null)
                {
                    var enums = new EnumValues();
                    foreach (var v in values)
                        enums.Values.Add(new EnumValue { Name = v.Name, Value = v.Value, Description = v.Description });
                    domain.SetPropertyValue(EnumProperty, enums);
                }
            }
            else
            {
                var attribute = (GxAttribute)obj;
                if (spec.Type != null) attribute.Type = spec.Type.Value;
                if (spec.Length != null) attribute.Length = spec.Length.Value;
                if (spec.Decimals != null) attribute.Decimals = spec.Decimals.Value;
                if (spec.Signed != null) attribute.SetPropertyValue("Signed", spec.Signed.Value);
            }
            // El setter de Type no marca el objeto como modificado y Save() no grabaría nada.
            obj.Dirty = true;
            return null;
        }

        /// <summary>Qué no quedó como se pidió en el objeto ya guardado, o null.</summary>
        public static string Verify(KBObject obj, DataTypeSpec spec, IReadOnlyList<EnumValueSpec> values)
        {
            if (obj is Domain domain)
            {
                var diff = spec.Mismatch(domain.Type, domain.Length, domain.Decimals, domain.Signed);
                if (diff != null) return diff;
                if (values == null) return null;
                var saved = domain.GetPropertyValue<EnumValues>(EnumProperty)?.Values ?? new List<EnumValue>();
                var same = saved.Count == values.Count
                    && values.All(v => saved.Any(s => s.Name == v.Name && s.Value == v.Value));
                return same ? null : $"valores enumerados: se pidieron {values.Count}, quedaron {saved.Count}" +
                    (saved.Count > 0 ? $" ({string.Join(", ", saved.Select(s => s.Name + "=" + s.Value))})" : string.Empty);
            }
            var attribute = (GxAttribute)obj;
            return spec.Mismatch(attribute.Type, attribute.Length, attribute.Decimals,
                spec.Signed != null && attribute.GetPropertyValue<bool>("Signed"));
        }
    }
}
