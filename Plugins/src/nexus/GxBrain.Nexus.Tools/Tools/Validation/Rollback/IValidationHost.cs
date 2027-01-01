using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>Lo que la validación con deshacer necesita además de la prueba.</summary>
    public interface IValidationHost : IRollbackHost
    {
        /// <summary>Especificación en curso; null = no se puede saber.</summary>
        bool? IsSpecifying { get; }

        /// <summary>Objetos de <paramref name="names"/> con pestaña abierta y cambios sin guardar.</summary>
        IList<string> UnsavedTabs(ICollection<string> names);

        /// <summary>Por cada objeto existente con esos nombres: "Tipo:Nombre [guid]" → versión.</summary>
        IDictionary<string, string> Stamps(ICollection<string> names);
    }
}
