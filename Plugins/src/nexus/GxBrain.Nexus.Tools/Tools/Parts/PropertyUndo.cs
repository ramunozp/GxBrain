using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Genexus.Common.CustomTypes;
using Artech.Genexus.Common.Objects;
using GxBrain.Nexus.Tools.Tools.Domains;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>
    /// Valor previo de lo que update_object_property va a cambiar. Cada captura devuelve cómo reponerlo sobre el
    /// objeto leído de nuevo: graba solo si difiere y devuelve el error o null.
    /// </summary>
    internal static class PropertyUndo
    {
        private const string EnumProperty = "IDEnumDefinedValues";

        /// <summary>null si el objeto no tiene esa propiedad (la escritura no cambiará nada).</summary>
        public static Func<KBObject, string> Capture(KBObject obj, string property)
        {
            if (obj is GxAttribute attribute && AttributePropertyNames.IsFormula(property))
                return Formula(attribute);
            if (DataTypeWriter.Supports(obj)
                && (DataTypeProperties.IsDataTypeProperty(property)
                    || obj is GxAttribute && AttributePropertyNames.IsDomain(property)))
                return DataType(obj);
            if (property.Equals("Description", StringComparison.OrdinalIgnoreCase))
                return Description(obj);
            var name = PropertyNameResolver.Resolve(property, obj.ContainsPropertyDefinition);
            return name == null ? null : Generic(obj, name);
        }

        private static Func<KBObject, string> Description(KBObject obj)
        {
            var old = obj.Description;
            return target =>
            {
                if (string.Equals(target.Description, old, StringComparison.Ordinal)) return null;
                target.Description = old;
                target.Save();
                return null;
            };
        }

        private static Func<KBObject, string> Generic(KBObject obj, string name)
        {
            bool wasDefault = obj.IsPropertyDefault(name);
            var old = obj.GetPropertyValue(name);
            return target =>
            {
                if (wasDefault ? target.IsPropertyDefault(name)
                               : !target.IsPropertyDefault(name) && PropertyReadBack.Matches(old, target.GetPropertyValue(name)))
                    return null;
                if (wasDefault) target.ResetProperty(name);
                else target.SetPropertyValue(name, old);
                target.Dirty = true;
                target.Save();
                return null;
            };
        }

        private static Func<KBObject, string> Formula(GxAttribute obj)
        {
            var old = obj.Formula?.ToString();
            return target =>
            {
                var attribute = (GxAttribute)target;
                if (AttributePropertyNames.SameFormula(old, attribute.Formula?.ToString())) return null;
                attribute.Formula = string.IsNullOrWhiteSpace(old)
                    ? null
                    : Artech.Genexus.Common.Objects.Formula.Parse(old, attribute, null);
                attribute.Dirty = true;
                attribute.Save();
                return null;
            };
        }

        // Dominio, tipo, largo, decimales, signo y valores enumerados: se influyen entre sí, van juntos.
        private static Func<KBObject, string> DataType(KBObject obj)
        {
            var domainId = BasedOn(obj)?.Id;
            var spec = Read(obj);
            var values = EnumsOf(obj as Domain);
            return target =>
            {
                bool changed = false;
                var current = BasedOn(target);
                if (current?.Id != domainId)
                {
                    var domain = domainId == null ? null : Domain.Get(target.Model, domainId.Value);
                    if (domainId != null && domain == null) return "el dominio anterior ya no existe en la KB.";
                    SetBasedOn(target, domain);
                    changed = true;
                }
                // Con dominio el tipo se hereda.
                if (domainId == null && (changed || spec.Differs(Read(target)) != null))
                {
                    DataTypeWriter.Apply(target, spec, null);
                    changed = true;
                }
                if (target is Domain targetDomain && !SameValues(values, EnumsOf(targetDomain)))
                {
                    if (values.Count == 0) targetDomain.ResetProperty(EnumProperty);
                    else
                    {
                        var enums = new EnumValues();
                        foreach (var v in values)
                            enums.Values.Add(new EnumValue { Name = v.Name, Value = v.Value, Description = v.Description });
                        targetDomain.SetPropertyValue(EnumProperty, enums);
                    }
                    changed = true;
                }
                if (!changed) return null;
                target.Dirty = true;
                target.Save();
                return null;
            };
        }

        private static Domain BasedOn(KBObject obj)
            => obj is Domain d ? d.DomainBasedOn : ((GxAttribute)obj).DomainBasedOn;

        private static void SetBasedOn(KBObject obj, Domain domain)
        {
            if (obj is Domain d) d.DomainBasedOn = domain;
            else ((GxAttribute)obj).DomainBasedOn = domain;
        }

        // Solo lo que el tipo usa.
        private static DataTypeSpec Read(KBObject obj)
        {
            var domain = obj as Domain;
            var attribute = obj as GxAttribute;
            var type = domain != null ? domain.Type : attribute.Type;
            var spec = new DataTypeSpec { Type = type };
            if (DataTypeSpec.UsesLength(type)) spec.Length = domain != null ? domain.Length : attribute.Length;
            if (type == eDBType.NUMERIC)
            {
                spec.Decimals = domain != null ? domain.Decimals : attribute.Decimals;
                spec.Signed = domain != null ? domain.Signed : attribute.GetPropertyValue<bool>("Signed");
            }
            return spec;
        }

        private static string Differs(this DataTypeSpec wanted, DataTypeSpec current)
            => wanted.Mismatch(current.Type.Value, current.Length ?? 0, current.Decimals ?? 0, current.Signed ?? false);

        private static List<(string Name, string Value, string Description)> EnumsOf(Domain domain)
            => domain?.GetPropertyValue<EnumValues>(EnumProperty)?.Values?
                   .Select(v => (v.Name, v.Value, v.Description)).ToList()
               ?? new List<(string, string, string)>();

        private static bool SameValues(List<(string Name, string Value, string Description)> a,
            List<(string Name, string Value, string Description)> b) => a.SequenceEqual(b);
    }
}
