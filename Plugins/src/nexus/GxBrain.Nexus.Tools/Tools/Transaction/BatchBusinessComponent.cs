using System;
using System.Collections.Generic;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Parts;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>
    /// Propiedad Business Component dentro del guardado conjunto: la cambia en memoria (sin guardar) con el
    /// mismo resultado y mensajes que update_object_property.
    /// </summary>
    internal sealed class BatchBusinessComponent
    {
        private static readonly GxLogger Log = GxLogger.For<BatchBusinessComponent>();

        public PartChange Apply(Artech.Genexus.Common.Objects.Transaction trn,
            IReadOnlyDictionary<string, object> parameters,
            List<Func<Artech.Genexus.Common.Objects.Transaction, string>> expected)
        {
            string property = parameters["propertyName"]?.ToString();
            string value = parameters["propertyValue"]?.ToString();
            if (!bool.TryParse(value, out bool wanted))
                return PartChange.Failed($"'{value}' no es True ni False.");
            var name = PropertyNameResolver.Resolve(property, trn.ContainsPropertyDefinition);
            if (name == null)
                return PartChange.Failed(PropertyNameResolver.UnknownMessage(property, $"Transaction:{trn.Name}", trn.Order));

            bool wasDefault = trn.IsPropertyDefault(name);
            var old = trn.GetPropertyValue(name);
            trn.SetPropertyValue(name, wanted);
            expected.Add(saved => PropertyReadBack.Matches(wanted, saved.GetPropertyValue(name))
                ? null
                : $"la propiedad '{property}' no quedó en '{value}'");
            Log.Debug($"'{property}'='{value}' aplicado en memoria a '{trn.Name}'.");
            return new PartChange
            {
                Payload = new { objectName = trn.Name, propertyName = property, newValue = value },
                Undo = () =>
                {
                    if (wasDefault) trn.ResetProperty(name);
                    else trn.SetPropertyValue(name, old);
                }
            };
        }
    }
}
