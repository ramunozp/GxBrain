using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>Foto de un objeto para saber si el plan puede romper a quienes lo usan.</summary>
    public sealed class ReviewObject
    {
        public string Type { get; set; }
        public string Name { get; set; }
        /// <summary>Firma (parm con sus tipos); "" = sin parm.</summary>
        public string Parm { get; set; } = "";
        /// <summary>Atributos, ítems, métodos o subtipos, con su tipo: si falta uno, algo puede romperse.</summary>
        public List<string> Members { get; set; } = new List<string>();
    }

    /// <summary>Lo que la revisión final lee de la KB. Nada de esto guarda.</summary>
    public interface IReviewHost
    {
        /// <summary>Claves de los objetos existentes con esos nombres.</summary>
        IList<string> FindKeys(ICollection<string> names);

        /// <summary>null = el objeto ya no existe.</summary>
        ReviewObject Read(string key);

        /// <summary>Claves de los objetos que referencian a ese.</summary>
        IList<string> Referencers(string key);

        /// <summary>Errores de GeneXus validando TODAS las partes, cambiadas o no.</summary>
        IList<string> Errors(string key);

        /// <summary>Código de todas las partes de texto del objeto.</summary>
        string Code(string key);

        IList<string> Variables(string key);
    }
}
