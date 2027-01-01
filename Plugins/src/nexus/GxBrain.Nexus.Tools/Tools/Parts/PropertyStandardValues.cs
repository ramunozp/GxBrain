using System;
using System.Collections.Generic;
using Artech.Architecture.Common.Objects;
using Artech.Common.Properties;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>
    /// Lee la lista de valores estándar de una propiedad del SDK (valor interno y texto visible). Si la propiedad
    /// no tiene lista, o el SDK falla al leerla, devuelve una lista vacía.
    /// </summary>
    public static class PropertyStandardValues
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(PropertyStandardValues));

        public static IReadOnlyList<PropertyChoiceResolver.Choice> ChoicesOf(KBObject obj, string propName)
        {
            var choices = new List<PropertyChoiceResolver.Choice>();
            try
            {
                var definition = obj.GetPropertyDefinition(propName);
                if (definition == null) return choices;
                // GetStandardValues y GetStandardNameFromValue existen en GX16 y GX18.
                foreach (var value in definition.GetStandardValues(obj))
                {
                    if (value == null) continue;
                    choices.Add(new PropertyChoiceResolver.Choice(value, definition.GetStandardNameFromValue(value)));
                }
                if (choices.Count == 0) AddFromConverter(obj, propName, choices);
            }
            catch (Exception ex)
            {
                Log.Warn($"[PropertyStandardValues] no se leyeron los valores de '{propName}', se toma como propiedad sin lista: {ex.Message}.");
                choices.Clear();
            }
            return choices;
        }

        // Muchas propiedades (ControlType, por ejemplo) no traen la lista en su definición sino en su conversor: es
        // el mismo camino que usa PropertiesObject.GetPropertyValueString para mostrar el texto en el IDE.
        private static void AddFromConverter(KBObject obj, string propName, List<PropertyChoiceResolver.Choice> choices)
        {
            var descriptor = obj.GetPropertyDescriptor(propName);
            if (descriptor?.Converter == null) return;
            var context = new TypeDescriptorContext(descriptor, obj);
            if (!descriptor.Converter.GetStandardValuesSupported(context)) return;
            var values = descriptor.Converter.GetStandardValues(context);
            if (values == null) return;
            foreach (var value in values)
                if (value != null)
                    choices.Add(new PropertyChoiceResolver.Choice(value, descriptor.Converter.ConvertToString(context, value)));
        }
    }
}
