using System;
using GxBrain.Core.Tools;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GxBrain.Sentinel.Execution
{
    // Limpieza de todo lo temporal que crea el DryRun. Dos fases: primero TODOS los objetos temporales y
    // recién después los atributos temporales — un atributo no se puede borrar mientras otro temporal
    // (ej. una Transaction que lo usa como clave foránea) todavía lo referencia.
    public partial class DryRunEngine
    {
        private const int MaxAttributeCleanupPasses = 5;

        private static bool IsTransactionType(string objType) =>
            string.Equals(objType, "Transaction", StringComparison.OrdinalIgnoreCase)
            || string.Equals(objType, "BC", StringComparison.OrdinalIgnoreCase);

        // Cierra el sandbox de ValidateStrong (corre siempre, también ante cancelación o excepción) y
        // libera los locks tomados en la Pasada 1.
        private void CleanupSandbox(Dictionary<string, GroupDryRunState> groupStates,
            IEnumerable<string> plannedTempAttrs, SubtypeTempPlan subtypes, SessionContext session)
        {
            var locked = groupStates.Values.Where(s => s.TempName != null).ToList();
            try
            {
                // Los dominios al final: los atributos temporales que se basan en ellos los retienen.
                var domains = locked.Where(s => s.Created
                    && string.Equals(s.ObjType, "Domain", StringComparison.OrdinalIgnoreCase)).ToList();
                // Un temporal renombrado se borra por su nombre actual; después, lo que quede con cualquiera de los dos.
                DeleteTempObjects(locked.Where(s => s.Created).Except(domains)
                    .Select(s => new GroupDryRunState { TempName = s.CurrentName, ObjType = s.ObjType }).ToList(), session);
                foreach (var s in locked.Where(s => s.Created)) DeleteTempPalette(s.CurrentName, s.ObjType, session);
                // Los colores, después de todas las paletas que los usan.
                foreach (var color in locked.SelectMany(s => s.TempColors).Distinct(StringComparer.OrdinalIgnoreCase))
                    DeleteTempIfExists(color, "ThemeColor", session);
                foreach (var renamed in locked.Where(s => s.RenamedTo != null))
                {
                    CleanupResidualTemp(renamed.TempName, renamed.ObjType, session);
                    CleanupResidualTemp(renamed.RenamedTo, renamed.ObjType, session);
                }

                // Después de las transacciones y antes de los atributos: grupos temporales y sus subtipos.
                var subtypeAttrs = DeleteSubtypeTemps(subtypes, session);

                var names = new HashSet<string>(plannedTempAttrs, StringComparer.OrdinalIgnoreCase);
                var createdNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var state in locked)
                {
                    // Transaction/BC auto-generan su atributo llave "{temp}Id"; borrar el objeto no lo borra.
                    if (IsTransactionType(state.ObjType)) names.Add(state.TempName + "Id");
                    createdNames.UnionWith(state.CreatedAttrNames);
                }
                names.UnionWith(createdNames);
                names.ExceptWith(subtypeAttrs);
                DeleteTempAttributes(names, createdNames, session);
                DeleteTempObjects(domains, session);
            }
            catch (Exception ex)
            {
                Log.Error("[DryRun] Falló la limpieza de temporales.", ex);
            }
            finally
            {
                foreach (var state in locked)
                    System.Threading.Monitor.Exit(GetTempLock(state.TempName));
                ReleaseSubtypeLocks(subtypes);
            }
        }

        // add_theme_color crea la paleta '{Theme}Palette' como objeto aparte: borrar el Theme no la borra.
        private void DeleteTempPalette(string themeName, string objType, SessionContext session)
        {
            if (!string.Equals(objType, "Theme", StringComparison.OrdinalIgnoreCase) || !TempNameBuilder.IsTempName(themeName)) return;
            DeleteTempIfExists(themeName + "Palette", "ColorPalette", session);
        }

        private void DeleteTempIfExists(string name, string objType, SessionContext session)
        {
            if (!TempNameBuilder.IsTempName(name) || TempStillExists(name, objType, session) != true) return;
            if (!TryDeleteTempObject(name, objType, session))
                Log.Warn($"[DryRun] No se pudo borrar el temporal '{name}' ({objType}).");
        }

        // Los temporales pueden referenciarse entre sí (ej. un Procedure temporal que llama a otro) y no se
        // calcula el orden de dependencia: se reintenta en varias vueltas. Con N objetos, N vueltas alcanzan.
        private void DeleteTempObjects(List<GroupDryRunState> pending, SessionContext session)
        {
            var left = DeleteInOneCall(pending.Select(s => new TemporaryRef { Name = s.TempName, Type = s.ObjType }).ToList(), session);
            foreach (var done in pending.Where(s => !left.Contains(s.TempName)))
                _uncopiedVarsByTemp.TryRemove(done.TempName, out _);
            pending = pending.Where(s => left.Contains(s.TempName)).ToList();

            int maxAttempts = pending.Count;
            for (int attempt = 0; attempt < maxAttempts && pending.Count > 0; attempt++)
                pending = pending.Where(s => !TryDeleteTempObject(s.TempName, s.ObjType, session)).ToList();

            foreach (var stuck in pending)
                Log.Warn($"[DryRun] No se pudo borrar temporal '{stuck.TempName}' tras {maxAttempts} reintento(s) — queda residual, se limpiará en la próxima corrida.");
        }

        private bool TryDeleteTempObject(string tempName, string objType, SessionContext session)
        {
            try
            {
                var del = _tools.Invoke("delete_object", new Dictionary<string, object>
                {
                    { "objectName", tempName },
                    { "objectType", objType },
                    { "confirm", true },
                    { "skipRecycleBin", true }
                }, session);
                if (del == null || !del.Success) return false;

                _uncopiedVarsByTemp.TryRemove(tempName, out _);
                if (TempStillExists(tempName, objType, session) == true)
                {
                    Log.Warn($"[DryRun] delete_object reportó éxito pero check_object_exists confirma que '{tempName}' ({objType}) sigue existiendo — el SDK no persistió el borrado.");
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] No se pudo borrar temporal '{tempName}' ({objType}): {ex.Message}");
                return false;
            }
        }

        // null = no se pudo determinar.
        private bool? TempStillExists(string name, string objType, SessionContext session)
        {
            try
            {
                var check = _tools.Invoke("check_object_exists", new Dictionary<string, object>
                {
                    { "objectName", name },
                    { "objectType", objType }
                }, session);
                if (check?.Success != true || check.Data == null) return null;
                var jo = check.Data as JObject ?? JObject.Parse(JsonConvert.SerializeObject(check.Data));
                return jo.Value<bool?>("exists");
            }
            catch (Exception ex)
            {
                Log.Warn($"[DryRun] No se pudo verificar el borrado de '{name}': {ex.Message}");
                return null;
            }
        }

        // Borra atributos creados por el DryRun. Solo nombres con el prefijo temporal o anotados como
        // creados por el propio DryRun ('createdNames') — nunca un atributo preexistente del usuario.
        // Repite mientras una vuelta logre borrar algo (un atributo puede depender de otro).
        private void DeleteTempAttributes(IEnumerable<string> names, ICollection<string> createdNames,
            SessionContext session)
        {
            var pending = names
                .Where(n => !string.IsNullOrWhiteSpace(n) && (TempNameBuilder.IsTempName(n) || createdNames.Contains(n)))
                .ToList();
            var errors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // Solo los nombres con prefijo temporal van en el borrado conjunto; el resto, uno por uno.
            var tempNames = pending.Where(TempNameBuilder.IsTempName)
                .Select(n => new TemporaryRef { Name = n, Type = ActionTarget.AttributeType }).ToList();
            var left = DeleteInOneCall(tempNames, session);
            pending.RemoveAll(n => TempNameBuilder.IsTempName(n) && !left.Contains(n));

            bool progressed = true;
            for (int pass = 0; pass < MaxAttributeCleanupPasses && progressed && pending.Count > 0; pass++)
            {
                progressed = false;
                foreach (var name in pending.ToList())
                {
                    try
                    {
                        var del = _tools.Invoke("delete_object", new Dictionary<string, object>
                        {
                            { "objectName", name },
                            { "objectType", ActionTarget.AttributeType },
                            { "confirm", true },
                            { "skipRecycleBin", true }
                        }, session);
                        if (del != null && del.Success)
                        {
                            pending.Remove(name);
                            progressed = true;
                            Log.Info($"[DryRun] Atributo temporal '{name}' limpiado.");
                            continue;
                        }
                        errors[name] = del?.Error;
                    }
                    catch (Exception ex)
                    {
                        errors[name] = ex.Message;
                        Log.Warn($"[DryRun] Excepción borrando el atributo '{name}': {ex.Message}");
                    }

                    // No existe (ej. nunca se llegó a crear): no hay nada que limpiar.
                    if (TempStillExists(name, ActionTarget.AttributeType, session) == false)
                        pending.Remove(name);
                }
            }

            foreach (var name in pending)
                Log.Warn($"[DryRun] No se pudo limpiar el atributo '{name}': {(errors.TryGetValue(name, out var e) ? e : "sin detalle")}");
        }
    }
}
