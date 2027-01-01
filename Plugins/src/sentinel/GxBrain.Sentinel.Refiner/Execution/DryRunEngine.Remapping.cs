using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;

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
            foreach (var key in new[] { "objectName", "targetObject" })
            {
                if (copy.TryGetValue(key, out var v) && v != null &&
                    string.Equals(v.ToString(), origName, StringComparison.OrdinalIgnoreCase))
                    copy[key] = tempName;
            }
            return copy;
        }

        // En el código, '&Nombre' es una variable y no se renombra aunque coincida con un objeto o atributo.
        // En el XML de un formulario la misma variable viene escapada: '&amp;Nombre'.
        // Claves de parámetro que llevan código GeneXus (rule/evento/part) donde una referencia a
        // atributo aparece INCRUSTADA en texto libre — necesitan reemplazo por regex con \b.
        private static readonly string[] CodeBearingParamKeys = { "rule", "eventCode", "content", "condition" };

        // Claves de parámetro cuyo VALOR ES, completo, un nombre de atributo (no texto libre) —
        // keyAttributeName (add_transaction_level), definedByAttribute (add_dataselector_condition),
        // basedOnAttribute (add_variable/add_sdt_item). Reemplazo exacto, no regex.
        private static readonly string[] ExactAttributeRefKeys =
            { "keyAttributeName", "definedByAttribute", "basedOnAttribute" };

        // Claves cuyo valor es el nombre de un dominio que el plan puede crear (temporal en la raíz).
        private static readonly string[] DomainRefKeys = { "basedOnDomain" };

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
                        replaced, $@"(?<!&|&amp;)\b{System.Text.RegularExpressions.Regex.Escape(kv.Key)}\b", kv.Value);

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

        // Módulo que el plan pide para cada objeto que crea ('module' de create_object). Solo los que lo indican.
        private static Dictionary<string, string> PlanObjectModules(IEnumerable<ToolCallEntry> plan)
        {
            var modules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in plan.Where(IsCreate))
            {
                var name = GetParam(a, "objectName");
                var module = GetParam(a, "module");
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(module))
                    modules[name] = module.Trim();
            }
            return modules;
        }

        // Quita el calificador de módulo que el plan le da a un objeto que él mismo crea ('Modulo.Objeto' con
        // module 'Modulo' queda 'Objeto'): el temporal se crea en la raíz, sin módulo delante. Vale también para
        // módulos anidados ('A.B.Objeto'). Solo fuera de literales entre comillas simples; un calificador de otro
        // módulo, o de un objeto que el plan no crea, no se toca.
        private static string StripPlanModuleQualifiers(string code, Dictionary<string, string> objectRenameMap,
            Dictionary<string, string> objectModules)
        {
            if (objectModules == null || objectModules.Count == 0) return code;
            var segments = code.Split('\'');
            for (int i = 0; i < segments.Length; i += 2) // índices pares: fuera de literales
            {
                foreach (var kv in objectModules)
                {
                    if (!objectRenameMap.ContainsKey(kv.Key)) continue;
                    segments[i] = System.Text.RegularExpressions.Regex.Replace(segments[i],
                        $@"(?<![\w&.]){System.Text.RegularExpressions.Regex.Escape(kv.Value)}\.(?={System.Text.RegularExpressions.Regex.Escape(kv.Key)}\b)",
                        string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                }
            }
            return string.Join("'", segments);
        }

        // Reescribe, en el código incrustado de una acción (rule/eventCode/content), las referencias a
        // OBJETOS (Transaction, Procedure, WebPanel, etc.) que este mismo plan también está creando —
        // mismo mecanismo que RemapAttributeReferences pero para nombres de objeto en vez de atributo.
        // Sin esto, un Procedure que hace New(OtraTransaccionNuevaDelMismoPlan) o
        // Call(OtroProcedureNuevoDelMismoPlan, ...) falla siempre en el sandbox del DryRun: el otro
        // objeto existe ahí con su nombre temporal (GxBTemp_X), pero el código sigue diciendo 'X' —
        // error de la VALIDACIÓN, no del plan real.
        private static Dictionary<string, object> RemapObjectReferences(
            Dictionary<string, object> pars, Dictionary<string, string> objectRenameMap,
            Dictionary<string, string> objectModules)
        {
            if (pars == null || objectRenameMap == null || objectRenameMap.Count == 0) return pars;

            foreach (var key in CodeBearingParamKeys)
            {
                if (!pars.TryGetValue(key, out var v) || !(v is string code) || string.IsNullOrEmpty(code))
                    continue;

                var replaced = StripPlanModuleQualifiers(code, objectRenameMap, objectModules);
                foreach (var kv in objectRenameMap)
                    replaced = System.Text.RegularExpressions.Regex.Replace(
                        replaced, $@"(?<!&|&amp;)\b{System.Text.RegularExpressions.Regex.Escape(kv.Key)}\b", kv.Value);

                if (!string.Equals(replaced, code, StringComparison.Ordinal))
                    pars[key] = replaced;
            }

            // Destino de una opción de menú o de una regla de URL Rewrite: el nombre completo de un objeto.
            if (pars.TryGetValue("targetObject", out var to) && to is string destination
                && !string.IsNullOrWhiteSpace(destination)
                && objectRenameMap.TryGetValue(StripPlanModuleQualifiers(destination.Trim(), objectRenameMap, objectModules),
                    out var tempDestination))
                pars["targetObject"] = tempDestination;

            foreach (var key in DomainRefKeys)
                if (pars.TryGetValue(key, out var domain) && domain != null
                    && objectRenameMap.TryGetValue(domain.ToString().Split('.').Last().Trim(), out var tempDomain))
                    pars[key] = tempDomain;

            // update_object_property: el valor puede ser la referencia a otro objeto del plan (OutputSDT de un Data
            // Provider, por ejemplo). Solo si coincide completo con el nombre, con o sin su módulo delante.
            if (pars.ContainsKey("propertyName") && pars.TryGetValue("propertyValue", out var pv) && pv is string reference
                && !string.IsNullOrWhiteSpace(reference))
            {
                var target = StripPlanModuleQualifiers(reference.Trim(), objectRenameMap, objectModules);
                if (objectRenameMap.TryGetValue(target, out var tempTarget)) pars["propertyValue"] = tempTarget;
            }

            // targetFolder (move_object_to_folder): si el destino es un objeto que ESTE plan crea (p. ej. un
            // Module nuevo), en el sandbox del DryRun existe con su nombre temporal (GxBTemp_), no con el real.
            // targetFolder suele apuntar a OTRO objeto del plan (no al que se está moviendo), por eso se
            // resuelve con el mapa GLOBAL, no con RemapName. Sin esto, mover un objeto a un módulo creado en el
            // MISMO plan falla siempre en el DryRun con un "carpeta/módulo no encontrado" falso (el plan real
            // es correcto). Coincidencia EXACTA por segmento, para contemplar rutas 'Modulo.SubModulo'; solo se
            // traduce el segmento que coincide exacto con un objeto del plan — nunca una carpeta preexistente.
            if (pars.TryGetValue("targetFolder", out var tf) && tf is string folder && !string.IsNullOrEmpty(folder))
            {
                var segments = folder.Split('.');
                bool changed = false;
                for (int i = 0; i < segments.Length; i++)
                    if (objectRenameMap.TryGetValue(segments[i], out var mappedSeg))
                    {
                        segments[i] = mappedSeg;
                        changed = true;
                    }
                if (changed) pars["targetFolder"] = string.Join(".", segments);
            }

            return pars;
        }
    }
}
