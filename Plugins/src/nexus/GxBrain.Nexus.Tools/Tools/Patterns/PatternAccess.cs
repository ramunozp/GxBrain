using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Descriptors;
using Artech.Architecture.Common.Objects;
using Artech.Packages.Patterns;
using Artech.Packages.Patterns.Definition;
using Artech.Packages.Patterns.Engine;
using Artech.Packages.Patterns.Objects;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Patterns
{
    /// <summary>
    /// Acceso de SOLO LECTURA al motor de patrones del SDK (Artech.Packages.Patterns): resuelve definiciones,
    /// abre instancias y obtiene su XML. Una responsabilidad: hablar con el SDK. La normalización a árbol
    /// vive en PatternXmlTree y la deducción de roles en PatternRoleMatcher (ambas sin SDK).
    /// Nunca guarda, marca dirty ni aplica el patrón. Sin estado: se crea una instancia por llamada de tool.
    ///
    /// Evidencia de reflexión (C:\GeneXus\18\Packages\Artech.Packages.Patterns.dll):
    ///  - PatternEngine es una clase estática pública: Patterns, GetPatternDefinition(Guid|string).
    ///  - PatternInstance.Get(KBObject parent, Guid patternId), GetInstances(KBModel, PatternDefinition[, OpenOptions]),
    ///    GetInstancesKeys(KBModel, PatternDefinition), GeneratedObjects, PatternPart, KBObject, LastInstance*.
    ///  - PatternInstance.OpenOptions { Default, SkipUpdate }.
    ///  - InstanceManager (estática): GetInstance(KBObject), IsInstanceObject(KBObject, out PatternDefinition).
    ///  - PatternBasePart.ToXmlDocument(), PatternVersion; KBObject.Dirty.
    /// </summary>
    public class PatternAccess
    {
        private static readonly GxLogger SLog = GxLogger.For<PatternAccess>();
        private readonly GxLogger _log = SLog;

        // Alias aceptados además del nombre exacto de la definición.
        private static readonly Dictionary<string, string> Aliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "WW+", "WorkWithPlus" }, { "WWP", "WorkWithPlus" }, { "WorkWith+", "WorkWithPlus" }
            };

        // ── Definiciones ──────────────────────────────────────────────────────────

        public List<PatternDefinition> GetInstalledDefinitions()
        {
            try
            {
                var list = PatternEngine.Patterns?.ToList() ?? new List<PatternDefinition>();
                _log.Info($"[Patterns] PatternEngine.Patterns (estático) devolvió {list.Count} definiciones: " +
                          string.Join(", ", list.Select(d => d.Name)));
                return list;
            }
            catch (Exception ex)
            {
                _log.Error("[Patterns] PatternEngine.Patterns falló; sin definiciones disponibles.", ex);
                return new List<PatternDefinition>();
            }
        }

        public PatternDefinition ResolveDefinition(string patternName, out string error)
        {
            error = null;
            var name = string.IsNullOrWhiteSpace(patternName) ? "WorkWithPlus" : patternName.Trim();
            if (Aliases.TryGetValue(name, out var real)) name = real;

            var all = GetInstalledDefinitions();
            var def = all.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
            if (def == null)
            {
                var avail = all.Count == 0 ? "(ninguno cargado)" : string.Join(", ", all.Select(d => d.Name));
                error = $"El patrón '{patternName}' no está instalado/cargado. Patrones disponibles: {avail}.";
            }
            return def;
        }

        public static List<PatternObjectTemplate> GetTemplates(PatternDefinition def)
        {
            var list = new List<PatternObjectTemplate>();
            if (def?.Objects == null) return list;
            foreach (var o in def.Objects)
                list.Add(new PatternObjectTemplate
                {
                    Id = o.Id,
                    TypeName = o.TypeDescriptor?.Name,
                    NameTemplate = o.Name
                });
            return list;
        }

        /// <summary>
        /// Plantillas de nombre reales de los settings del patrón en la KB (solo lectura:
        /// PatternSettings.Get + PatternPart.ToXmlDocument; loguea Dirty antes/después). Lista vacía si no hay settings.
        /// </summary>
        public List<PatternObjectTemplate> GetSettingsTemplates(KBModel model, PatternDefinition def,
            IEnumerable<PatternObjectTemplate> defTemplates)
        {
            try
            {
                if (model == null || def == null) return new List<PatternObjectTemplate>();
                var xml = GetSettingsXml(model, def);
                if (xml == null) return new List<PatternObjectTemplate>();
                var list = PatternSettingsNaming.FromSettingsXml(xml, defTemplates);
                _log.Info("[Patterns][Rol] Plantillas de settings: " +
                          string.Join(", ", list.Select(t => $"{t.SettingsAttribute}={t.NameTemplate}{(t.FromSettingsXml ? "" : "(default)")}")));
                return list;
            }
            catch (Exception ex)
            {
                _log.Warn($"[Patterns][Rol] No se pudieron leer los settings de '{def?.Name}': {ex.Message}");
                return new List<PatternObjectTemplate>();
            }
        }

        /// <summary>XML de los settings del patrón en la KB (solo lectura). Null si la KB no los tiene.</summary>
        public string GetSettingsXml(KBModel model, PatternDefinition def)
        {
            var settings = PatternSettings.Get(model, def);
            if (settings == null)
            {
                _log.Info($"[Patterns] Sin settings de '{def.Name}' en la KB; se usa la definición.");
                return null;
            }
            bool before = SafeDirty(settings);
            var xml = settings.PatternPart?.ToXmlDocument()?.OuterXml;
            _log.Info($"[Patterns] Settings de '{def.Name}' leídos ({xml?.Length ?? 0} chars). " +
                      $"Dirty antes={before} después={SafeDirty(settings)}.");
            return xml;
        }

        // ── Instancias ────────────────────────────────────────────────────────────

        /// <summary>
        /// Busca la instancia a partir de 'objectName': primero como objeto padre (Transaction, WebPanel...),
        /// luego como nombre de la propia instancia. Devuelve null y 'error' accionable si no existe.
        /// </summary>
        public PatternInstance FindInstance(KBModel model, PatternDefinition def, string objectName,
            string objectType, out KBObject parent, out string error)
        {
            parent = null;
            error = null;

            var candidates = FindObjectsByName(model, objectName, objectType).ToList();
            foreach (var cand in candidates)
            {
                PatternInstance inst = null;
                bool dirtyBefore = SafeDirty(cand);
                try { inst = PatternInstance.Get(cand, def.Id); }
                catch (Exception ex)
                {
                    _log.Warn($"[Patterns] PatternInstance.Get('{cand.Name}', {def.Name}) falló: {ex.Message}");
                }
                if (inst != null)
                {
                    parent = inst.KBObject ?? cand;
                    _log.Info($"[Patterns][H4] Instancia '{inst.Name}' abierta con PatternInstance.Get(parent,id). " +
                              $"Dirty padre antes={dirtyBefore} después={SafeDirty(cand)}; Dirty instancia={SafeDirty(inst)}.");
                    return inst;
                }
            }

            // ¿Es el nombre de la instancia (ej. WorkWithPlusCliente)?
            try
            {
                foreach (var i in PatternInstance.GetInstances(model, def, PatternInstance.OpenOptions.SkipUpdate))
                {
                    if (i == null) continue;
                    if (string.Equals(i.Name, objectName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(SafeFullName(i), objectName, StringComparison.OrdinalIgnoreCase))
                    {
                        parent = i.KBObject;
                        _log.Info($"[Patterns] '{objectName}' resuelto como nombre de instancia (padre '{parent?.Name}').");
                        return i;
                    }
                }
            }
            catch (Exception ex)
            {
                _log.Warn($"[Patterns] Búsqueda por nombre de instancia falló: {ex.Message}");
            }

            if (candidates.Count == 0)
                error = $"No existe un objeto ni una instancia de patrón llamada '{objectName}' en la KB.";
            else
            {
                parent = candidates[0];
                error = $"El objeto '{objectName}' ({TypeName(candidates[0])}) no tiene instancia del patrón {def.Name}. " +
                        $"Usa list_pattern_instances (patternName='{def.Name}') para ver qué objetos la tienen.";
            }
            return null;
        }

        public IEnumerable<KBObject> FindObjectsByName(KBModel model, string name, string type)
        {
            if (model == null || string.IsNullOrWhiteSpace(name)) yield break;
            Guid? typeId = null;
            if (!string.IsNullOrWhiteSpace(type))
            {
                var d = KBObjectDescriptor.Get(type);
                if (d != null) typeId = d.Id;
            }
            foreach (var o in model.Objects.GetAll())
            {
                if (!string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (typeId.HasValue && o.Type != typeId.Value) continue;
                yield return o;
            }
        }

        /// <summary>XML crudo de la instancia (PatternInstancePart.ToXmlDocument). Null si no se pudo.</summary>
        public string GetInstanceXml(PatternInstance inst)
        {
            try
            {
                var part = inst.PatternPart;
                if (part == null) return null;
                bool before = SafeDirty(inst);
                var doc = part.ToXmlDocument();
                _log.Info($"[Patterns][H4] ToXmlDocument OK ({doc?.OuterXml?.Length ?? 0} chars). Dirty instancia antes={before} después={SafeDirty(inst)}.");
                return doc?.OuterXml;
            }
            catch (Exception ex)
            {
                _log.Error($"[Patterns] No se pudo obtener el XML de la instancia '{inst?.Name}'.", ex);
                return null;
            }
        }

        // ── Utilidades de lectura ────────────────────────────────────────────────

        public static string TypeName(KBObject o) => o?.TypeDescriptor?.Name ?? o?.Type.ToString();

#if !GX16
        public static string Iso(TimestampData t)
        {
            try { return t == null || t.Timestamp == default(DateTime) ? null : t.Timestamp.ToString("s"); }
            catch (Exception ex) { SLog.Warn($"[Patterns] Timestamp ilegible: {ex.Message}"); return null; }
        }
#endif

        public static string SafeFullName(PatternInstance i)
        {
            try { return i.GetFullName(); } catch (Exception ex) { SLog.Warn($"[Patterns] GetFullName falló: {ex.Message}"); return null; }
        }

        public static bool SafeDirty(KBObject o)
        {
            try { return o != null && o.Dirty; } catch (Exception ex) { SLog.Warn($"[Patterns] Dirty ilegible: {ex.Message}"); return false; }
        }

        public static string Version(PatternInstance i)
        {
#if GX16
            // PatternInstancePart.PatternVersion no existe en GX16.
            return null;
#else
            try { return i.PatternPart?.PatternVersion?.ToString(); } catch (Exception ex) { SLog.Warn($"[Patterns] PatternVersion ilegible: {ex.Message}"); return null; }
#endif
        }
    }
}
