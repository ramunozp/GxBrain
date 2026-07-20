using System;
using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Sentinel.Execution
{
    // Reescribe referencias a objetos/atributos dentro de los parámetros de una action para que
    // apunten al nombre temporal usado por el DryRun — ver ValidateStrong en DryRunEngine.cs.
    public partial class DryRunEngine
    {
        // Reemplaza el objectName original por el temporal en los parámetros de una action.
        private static Dictionary<string, object> RemapName(Dictionary<string, object> pars, string origName, string tempName)
        {
            var copy = pars != null ? new Dictionary<string, object>(pars) : new Dictionary<string, object>();
            foreach (var key in new[] { "objectName", "newObjectName", "targetObject" })
            {
                if (copy.TryGetValue(key, out var v) && v != null &&
                    string.Equals(v.ToString(), origName, StringComparison.OrdinalIgnoreCase))
                    copy[key] = tempName;
            }
            return copy;
        }

        // Claves de parámetro que llevan código GeneXus (rule/evento/part) donde una referencia a
        // atributo aparece INCRUSTADA en texto libre — necesitan reemplazo por regex con \b.
        private static readonly string[] CodeBearingParamKeys = { "rule", "eventCode", "content" };

        // Claves de parámetro cuyo VALOR ES, completo, un nombre de atributo (no texto libre) —
        // keyAttributeName (add_transaction_level), definedByAttribute (add_dataselector_condition),
        // basedOnAttribute (add_variable/add_sdt_item). Reemplazo exacto, no regex.
        private static readonly string[] ExactAttributeRefKeys =
            { "keyAttributeName", "definedByAttribute", "basedOnAttribute" };

        // Claves de parámetro con una LISTA de nombres de atributo separados por coma —
        // columns (table_manage_index). Cada elemento se remapea por separado.
        private static readonly string[] CommaListAttributeRefKeys = { "columns" };

        // Reescribe, en TODOS los lugares donde puede aparecer una referencia a un atributo, los
        // nombres que este mismo DryRun ya prefijó con GxBTemp_ (ver attrRenameMap en ValidateStrong):
        // código incrustado (rule/eventCode/content), valor exacto (keyAttributeName/
        // definedByAttribute/basedOnAttribute) y listas separadas por coma (columns). En el fondo, todo
        // objeto/atributo que viaja al objeto temporal debe ajustarse a su nombre temporal en TODA
        // referencia — no solo en la Part donde se lo crea. Sin esto, un plan que crea un atributo y lo
        // usa en OTRA acción del mismo grupo (rule, nivel hijo, índice, condición de DataSelector, etc.)
        // falla siempre en el temporal: el atributo existe como 'GxBTemp_X' pero la referencia sigue
        // diciendo 'X' — un error de la VALIDACIÓN, no del plan real. \b evita reemplazos parciales
        // (ej. 'LineaSubtotal' dentro de 'LineaSubtotal2').
        private static Dictionary<string, object> RemapAttributeReferences(
            Dictionary<string, object> pars, Dictionary<string, string> attrRenameMap)
        {
            if (attrRenameMap == null || attrRenameMap.Count == 0) return pars;

            foreach (var key in CodeBearingParamKeys)
            {
                if (!pars.TryGetValue(key, out var v) || !(v is string code) || string.IsNullOrEmpty(code))
                    continue;

                var replaced = code;
                foreach (var kv in attrRenameMap)
                    replaced = System.Text.RegularExpressions.Regex.Replace(
                        replaced, $@"\b{System.Text.RegularExpressions.Regex.Escape(kv.Key)}\b", kv.Value);

                if (!string.Equals(replaced, code, StringComparison.Ordinal))
                    pars[key] = replaced;
            }

            foreach (var key in ExactAttributeRefKeys)
            {
                if (pars.TryGetValue(key, out var v) && v != null
                    && attrRenameMap.TryGetValue(v.ToString(), out var mapped))
                    pars[key] = mapped;
            }

            foreach (var key in CommaListAttributeRefKeys)
            {
                if (!pars.TryGetValue(key, out var v) || !(v is string list) || string.IsNullOrEmpty(list))
                    continue;

                var parts = list.Split(',')
                    .Select(c => attrRenameMap.TryGetValue(c.Trim(), out var mapped) ? mapped : c)
                    .ToArray();
                pars[key] = string.Join(",", parts);
            }

            return pars;
        }

        // Reescribe, en el código incrustado de una acción (rule/eventCode/content), las referencias a
        // OBJETOS (Transaction, Procedure, WebPanel, etc.) que este mismo plan también está creando —
        // mismo mecanismo que RemapAttributeReferences pero para nombres de objeto en vez de atributo.
        // Sin esto, un Procedure que hace New(OtraTransaccionNuevaDelMismoPlan) o
        // Call(OtroProcedureNuevoDelMismoPlan, ...) falla siempre en el sandbox del DryRun: el otro
        // objeto existe ahí con su nombre temporal (GxBTemp_X), pero el código sigue diciendo 'X' —
        // error de la VALIDACIÓN, no del plan real.
        private static Dictionary<string, object> RemapObjectReferences(
            Dictionary<string, object> pars, Dictionary<string, string> objectRenameMap)
        {
            if (pars == null || objectRenameMap == null || objectRenameMap.Count == 0) return pars;

            foreach (var key in CodeBearingParamKeys)
            {
                if (!pars.TryGetValue(key, out var v) || !(v is string code) || string.IsNullOrEmpty(code))
                    continue;

                var replaced = code;
                foreach (var kv in objectRenameMap)
                    replaced = System.Text.RegularExpressions.Regex.Replace(
                        replaced, $@"\b{System.Text.RegularExpressions.Regex.Escape(kv.Key)}\b", kv.Value);

                if (!string.Equals(replaced, code, StringComparison.Ordinal))
                    pars[key] = replaced;
            }

            return pars;
        }
    }
}
