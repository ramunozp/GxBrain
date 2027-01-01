using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>Cómo se guarda un atributo de una Transaction (parte pura, sin SDK).</summary>
    public sealed class AttributeStorage
    {
        /// <summary>null = desconocido (el nivel todavía no tiene tabla asociada).</summary>
        public bool? IsInferred { get; set; }
        public bool IsFormula { get; set; }
        public bool IsRedundant { get; set; }

        /// <summary>Valor efectivo de 'Nullable' como lo muestra el IDE, a partir del nombre del enum del SDK.</summary>
        public static string NullableText(string sdkValue)
            => sdkValue == "True" ? "Yes" : sdkValue == "False" ? "No" : sdkValue;

        /// <summary>Resumen del listado: cuántos son columnas de la tabla y cuántos no.</summary>
        public static string Summary(IReadOnlyCollection<AttributeStorage> attributes)
        {
            if (attributes.Any(a => a.IsInferred == null))
                return $"{attributes.Count} atributos; el nivel no tiene tabla asociada: no se sabe cuáles se guardan.";

            int inferred = attributes.Count(a => a.IsInferred == true);
            int formulas = attributes.Count(a => a.IsInferred == false && a.IsFormula && !a.IsRedundant);
            int stored   = attributes.Count - inferred - formulas;
            var text = $"{attributes.Count} atributos: {stored} almacenados, {inferred} inferidos";
            if (formulas > 0) text += $", {formulas} fórmulas no almacenadas";
            text += ". Los marcados isInferred=true no son columnas de la tabla.";
            if (formulas > 0) text += " Las fórmulas (isFormula=true sin isRedundant) tampoco.";
            return text;
        }
    }
}
