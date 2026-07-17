using System.Net;
using System.Text;

namespace GxBrain.Core.Models
{
    // Arma el HTML de la tabla a partir de datos crudos (TablePayload). Función pura,
    // siempre el mismo resultado para la misma entrada — reemplaza al LLM en esta tarea
    // porque generar HTML repetitivo a mano dentro de un string JSON es donde el modelo
    // (sobre todo uno gratis/chico) tiende a romper el formato.
    public static class TableRenderer
    {
        public static string Render(TablePayload table)
        {
            if (table == null || table.Headers == null || table.Headers.Count == 0)
                return string.Empty;

            var sb = new StringBuilder();
            sb.Append("<table><thead><tr>");
            foreach (var h in table.Headers)
                sb.Append("<th>").Append(WebUtility.HtmlEncode(h ?? string.Empty)).Append("</th>");
            sb.Append("</tr></thead><tbody>");

            if (table.Rows != null)
            {
                foreach (var row in table.Rows)
                {
                    sb.Append("<tr>");
                    if (row != null)
                        foreach (var cell in row)
                            sb.Append("<td>").Append(WebUtility.HtmlEncode(cell ?? string.Empty)).Append("</td>");
                    sb.Append("</tr>");
                }
            }

            sb.Append("</tbody></table>");
            return sb.ToString();
        }
    }
}
