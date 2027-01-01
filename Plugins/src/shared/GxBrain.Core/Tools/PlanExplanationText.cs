using System.Collections.Generic;
using System.Text;

namespace GxBrain.Core.Tools
{
    /// <summary>
    /// Cabecera del resumen de un plan para el usuario. Funciones puras, sin acceso a la KB.
    /// Solo afirma "validado" cuando el plan pasó DryRun contra GeneXus; sin DryRun dice que está por validar.
    /// </summary>
    public static class PlanExplanationText
    {
        /// <summary>
        /// Primera línea del resumen: estado de validación, objetos y tipo. Ej: "Plan validado y corregido
        /// contra GeneXus — Trn (Transaction)." o "Plan por validar, fase a fase — Trn (Transaction)."
        /// </summary>
        /// <param name="readOnlyReview">true con solo lectura: el plan se revisó leyendo la KB; GeneXus no lo compiló.</param>
        public static string Header(bool validatedWithDryRun, IList<string> objNames, string objType, bool readOnlyReview = false)
        {
            var sb = new StringBuilder(readOnlyReview
                ? "Plan revisado leyendo la KB; GeneXus todavía no lo compiló"
                : validatedWithDryRun
                    ? "Plan validado y corregido contra GeneXus"
                    : "Plan por validar, fase a fase");
            if (objNames != null && objNames.Count > 0) sb.Append(" — ").Append(string.Join(", ", objNames));
            if (!string.IsNullOrEmpty(objType)) sb.Append(" (").Append(objType).Append(")");
            sb.Append(".");
            return sb.ToString();
        }
    }
}
