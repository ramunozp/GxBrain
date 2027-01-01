using System;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Parts;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;

namespace GxBrain.Nexus.Tools.Tools.Domains
{
    /// <summary>update_object_property para el dominio y la fórmula de un Attribute.</summary>
    public static class AttributeProperties
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(AttributeProperties));

        public static bool Handles(KBObject obj, string property) => obj is GxAttribute
            && (AttributePropertyNames.IsDomain(property) || AttributePropertyNames.IsFormula(property));

        /// <summary>Dominio por nombre, con o sin módulo ('Modulo.Dominio'), o null.</summary>
        public static Domain FindDomain(KBModel model, string value)
            => Domain.GetAll(model).FirstOrDefault(d =>
                AttributePropertyNames.NamesDomain(value, d.Name, d.QualifiedName.ToString()));

        /// <summary>'validateOnly' comprueba el valor sin tocar el atributo (validación del plan).</summary>
        public static ToolResult Update(KBModel model, KBObject obj, Func<KBObject> reload, string property,
            string value, string label, bool validateOnly)
        {
            var attribute = (GxAttribute)obj;
            return AttributePropertyNames.IsDomain(property)
                ? SetDomain(model, attribute, reload, property, value, label, validateOnly)
                : SetFormula(attribute, reload, property, value, label, validateOnly);
        }

        private static ToolResult SetDomain(KBModel model, GxAttribute attribute, Func<KBObject> reload,
            string property, string value, string label, bool validateOnly)
        {
            var domain = FindDomain(model, value);
            if (domain == null)
                return ToolResult.Fail($"No se cambió '{property}' en '{label}': el Domain '{value}' no existe en la KB.");
            if (validateOnly) return Done(attribute, property, value);

            // El SDK limpia el tipo propio del atributo al asignar el dominio: pasa a heredarlo.
            attribute.DomainBasedOn = domain;
            attribute.Dirty = true;
            attribute.Save();

            var saved = ((GxAttribute)reload()).DomainBasedOn;
            if (saved == null || !saved.Key.Equals(domain.Key))
                return NotSaved(property, label, $"se pidió el dominio '{domain.Name}' y quedó '{saved?.Name}'");
            return Done(attribute, property, value);
        }

        private static ToolResult SetFormula(GxAttribute attribute, Func<KBObject> reload, string property,
            string value, string label, bool validateOnly)
        {
            // El parser del SDK lanza ValidationException con el detalle si la expresión no es válida.
            var formula = Formula.Parse(value, attribute, null);
            if (formula == null)
                return ToolResult.Fail($"No se cambió '{property}' en '{label}': '{value}' no es una fórmula válida.");
            if (validateOnly) return Done(attribute, property, value);

            attribute.Formula = formula;
            attribute.Dirty = true;
            attribute.Save();

            var saved = ((GxAttribute)reload()).Formula?.ToString();
            if (!AttributePropertyNames.SameFormula(formula.ToString(), saved))
                return NotSaved(property, label, $"se pidió '{value}' y quedó '{saved}'");
            return Done(attribute, property, value);
        }

        private static ToolResult Done(GxAttribute attribute, string property, string value)
            => ToolResult.Ok(new { objectName = attribute.Name, propertyName = property, newValue = value });

        private static ToolResult NotSaved(string property, string label, string detail)
        {
            var message = PropertyReadBack.FailMessage(property, label, detail);
            Log.Warn($"[update_object_property] {message}");
            return ToolResult.Fail(message);
        }
    }
}
