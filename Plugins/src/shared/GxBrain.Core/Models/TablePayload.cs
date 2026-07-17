using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    // Datos crudos de una tabla que el LLM devuelve (sin HTML). El renderizado a HTML
    // lo hace código determinístico, nunca el modelo, para eliminar el riesgo de
    // marcado mal formado o JSON roto por contenido tabular largo.
    public class TablePayload
    {
        public List<string> Headers { get; set; } = new List<string>();
        public List<List<string>> Rows { get; set; } = new List<List<string>>();
    }
}
