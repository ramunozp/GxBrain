using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>
    /// Objetos tal como los ve el SDK (incluye tablas, índices, atributos, grupos de subtipos y dominios):
    /// datos generales, propiedades (guardadas y calculadas), cada parte y referencias; además las pestañas.
    /// </summary>
    public static class KbObjectsSnapshot
    {
        public const string Section = "objetos";
        /// <summary>Las mismas instancias que estaban vivas antes de aplicar, releídas.</summary>
        public const string LiveSection = "instancias-vivas";
        public const string TabsSection = "pestañas";
        private const int PhotoSeconds = 120;
        private static readonly GxLogger Log = GxLogger.For(typeof(KbObjectsSnapshot));

        /// <summary>Todos los objetos (names null) o los nombrados y los que estos referencian.</summary>
        public static List<KBObject> Select(KBModel model, ICollection<string> names)
        {
            var all = model.Objects.GetAll().ToList();
            if (names == null) return all;
            var named = all.Where(o => names.Contains(o.Name)).ToList();
            var targets = new HashSet<string>(named.SelectMany(o => o.GetReferences()).Select(r => r.To.ToString()), StringComparer.Ordinal);
            return named.Union(all.Where(o => targets.Contains(o.Key.ToString()))).ToList();
        }

        public static void Read(IEnumerable<KBObject> objects, KbSnapshot snapshot, string section)
        {
            snapshot.Section(section);
            var watch = Stopwatch.StartNew();
            foreach (var obj in objects)
            {
                if (watch.Elapsed.TotalSeconds > PhotoSeconds)
                {
                    Log.Warn($"[probe_rollback] Lectura de objetos cortada a los {PhotoSeconds} s.");
                    snapshot.Failures.Add($"Objetos: la lectura superó {PhotoSeconds} s, quedaron sin verificar.");
                    return;
                }
                var key = "";
                Func<string, Func<string>, string> safe = (what, read) => Safe(snapshot, key + " " + what, read);
                key = $"{safe("tipo", () => obj.TypeDescriptor?.Name)}:{safe("nombre", () => obj.Name)} [{obj.Guid}]";
                snapshot.Add(section, key + " datos", safe("datos", () => string.Join("; ",
                    "clave=" + obj.Key, "módulo=" + obj.Module?.Name, "versión=" + obj.VersionId,
                    "fecha=" + obj.Timestamp.ToString("o", CultureInfo.InvariantCulture),
                    "modificado=" + obj.LastUpdate.ToString("o", CultureInfo.InvariantCulture),
                    "descripción=" + obj.Description)));
                snapshot.Add(section, key + " propiedades", safe("propiedades", () => Hash(obj.SerializeToXml())));
                snapshot.Add(section, key + " propiedades-calculadas", safe("propiedades calculadas", () =>
                {
                    var values = new List<string>();
                    foreach (var p in obj.Properties)
                        values.Add(p.Name + "=" + Convert.ToString((object)p.Value, CultureInfo.InvariantCulture));
                    values.Sort(StringComparer.Ordinal);
                    return Hash(string.Join("\n", values));
                }));
                try
                {
                    foreach (KBObjectPart part in obj.Parts)
                    {
                        var name = safe("parte", () => part.TypeDescriptor?.Name ?? part.Type.ToString());
                        snapshot.Add(section, $"{key} parte {name}", safe("parte " + name, () => Hash(part.SerializeToXml())));
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"[probe_rollback] No se pudieron leer las partes de '{key}': {ex.Message}");
                    snapshot.Failures.Add($"Objetos: no se pudieron leer las partes de '{key}'.");
                }
                snapshot.Add(section, key + " referencias", safe("referencias", () => Hash(string.Join("\n",
                    obj.GetReferences().Select(r => r.To + "/" + r.ReferenceType).OrderBy(r => r, StringComparer.Ordinal)))));
            }
        }

        public static void ReadTabs(KBModel model, KbSnapshot snapshot)
        {
            snapshot.Section(TabsSection);
            try
            {
                var manager = UIServices.IsDocumentManagerAvailable ? UIServices.DocumentManager : null;
                if (manager == null)
                {
                    snapshot.Failures.Add("Pestañas: DocumentManager no disponible.");
                    return;
                }
                foreach (KBObject obj in model.Objects.GetAll())
                    if (manager.IsOpenDocument(obj, out var doc) && doc != null)
                        snapshot.Add(TabsSection, $"{obj.TypeDescriptor?.Name}:{obj.Name} [{obj.Guid}]",
                            doc.Dirty ? "con cambios sin guardar" : "sin cambios");
            }
            catch (Exception ex)
            {
                Log.Warn($"[probe_rollback] No se pudieron leer las pestañas: {ex.Message}");
                snapshot.Failures.Add("Pestañas: " + ex.Message);
            }
        }

        private static string Safe(KbSnapshot snapshot, string what, Func<string> read)
        {
            try { return read() ?? ""; }
            catch (Exception ex)
            {
                Log.Warn($"[probe_rollback] Lectura fallida ({what}): {ex.Message}");
                snapshot.Failures.Add($"Objetos: no se pudo leer {what}.");
                return "ERROR " + ex.GetType().Name;
            }
        }

        private static string Hash(string text)
        {
            using (var sha = SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""))).Replace("-", "");
        }
    }
}
