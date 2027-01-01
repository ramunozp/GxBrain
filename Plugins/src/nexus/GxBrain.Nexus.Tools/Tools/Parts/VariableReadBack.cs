using Artech.Genexus.Common;
using Artech.Genexus.Common.Parts;
using GxBrain.Nexus.Tools.Tools.Domains;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    /// <summary>Lo que se relee de una variable y su comparación con lo pedido (lo no pedido queda en null).</summary>
    public sealed class VariableReadBack
    {
        public eDBType? Type { get; set; }
        public int? Length { get; set; }
        public int? Decimals { get; set; }
        public bool? IsCollection { get; set; }
        public string BasedOnAttribute { get; set; }
        public string BasedOnDomain { get; set; }
        public string Description { get; set; }

        /// <summary>Foto de una variable; sirve como lo esperado al copiarla o como lo leído.</summary>
        public static VariableReadBack From(Variable v) => new VariableReadBack
        {
            Type = v.Type,
            Length = v.Length,
            Decimals = v.Decimals,
            IsCollection = v.IsCollection,
            BasedOnAttribute = v.AttributeBasedOn?.Name,
            BasedOnDomain = v.DomainBasedOn?.Name,
            Description = v.Description
        };

        /// <summary>Diferencias de lo esperado (this) contra lo leído, o null. Variable inexistente: error.</summary>
        public string Mismatch(VariableReadBack actual)
        {
            if (actual == null) return "la variable no quedó en el objeto";
            var diff = new ReadBackDiff().Note(new DataTypeSpec { Type = Type, Length = Length, Decimals = Decimals }
                .Mismatch(actual.Type ?? default(eDBType), actual.Length ?? 0, actual.Decimals ?? 0, false));
            if (IsCollection != null) diff.Add("colección", IsCollection, actual.IsCollection);
            if (BasedOnAttribute != null) diff.Add("atributo base", BasedOnAttribute, actual.BasedOnAttribute);
            if (BasedOnDomain != null) diff.Add("dominio base", BasedOnDomain, actual.BasedOnDomain);
            if (Description != null) diff.Add("descripción", Description, actual.Description);
            return diff.Result;
        }
    }
}
