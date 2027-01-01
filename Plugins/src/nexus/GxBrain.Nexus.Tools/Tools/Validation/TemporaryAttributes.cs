using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Artech.Architecture.Common.Objects;
using GxBrain.Logging;
using GxAttribute = Artech.Genexus.Common.Objects.Attribute;

namespace GxBrain.Nexus.Tools.Tools.Validation
{
    /// <summary>
    /// Atributos nuevos que la validación en memoria tiene que grabar con nombre temporal. Sin Save no
    /// tienen Id propio y WebFormPart.ValidateData, que indexa por Id los atributos de la estructura,
    /// falla con "An item with the same key has already been added". Lleva el renombre y los borra.
    /// </summary>
    internal sealed class TemporaryAttributes
    {
        private static readonly GxLogger Log = GxLogger.For<TemporaryAttributes>();

        private readonly KBModel _model;
        private readonly Dictionary<string, string> _tempNames;
        private readonly Dictionary<string, string> _renames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<GxAttribute> _saved = new List<GxAttribute>();
        private readonly HashSet<string> _shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private List<GxAttribute> _residuals;

        /// <param name="tempNames">Nombre real → temporal de los atributos que el grupo puede crear.</param>
        /// <param name="shared">Nombre real → temporal de los que ya grabó el DryRun (no se borran aquí).</param>
        public TemporaryAttributes(KBModel model, IDictionary<string, string> tempNames,
            IDictionary<string, string> shared = null)
        {
            _model = model;
            _tempNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in tempNames ?? new Dictionary<string, string>()) _tempNames[kv.Key] = kv.Value;
            foreach (var kv in shared ?? new Dictionary<string, string>())
            {
                _tempNames.Remove(kv.Key);
                _renames[kv.Key] = kv.Value;
                _shared.Add(kv.Value);
            }
        }

        /// <summary>El atributo lo grabó el DryRun para varios objetos: no se modifica ni se borra aquí.</summary>
        public bool IsShared(string currentName) => _shared.Contains(currentName);

        /// <summary>Nombre con el que el atributo existe mientras se valida.</summary>
        public string Current(string realName)
            => _renames.TryGetValue(realName, out var temp) ? temp : realName;

        /// <summary>
        /// Atributo nuevo, todavía sin grabar, con el nombre temporal. null si no se recibió nombre temporal
        /// o quedó un residuo que no se puede borrar.
        /// </summary>
        public GxAttribute New(string realName)
        {
            if (!_tempNames.TryGetValue(realName, out var temp)) return null;
            // Una sola lectura de la KB para los residuos de todos los nombres temporales.
            if (_residuals == null) _residuals = Find(_tempNames.Values);
            var residual = _residuals.FirstOrDefault(a => string.Equals(a.Name, temp, StringComparison.OrdinalIgnoreCase));
            if (residual != null && !TryDelete(residual)) return null;
            _renames[realName] = temp;
            return new GxAttribute(_model) { Name = temp };
        }

        /// <summary>Graba (o vuelve a grabar) un atributo devuelto por <see cref="New"/>.</summary>
        public void Save(GxAttribute attr)
        {
            attr.Save();
            _saved.RemoveAll(a => string.Equals(a.Name, attr.Name, StringComparison.OrdinalIgnoreCase));
            _saved.Add(attr);
        }

        /// <summary>Referencias del código a los atributos renombrados (no toca variables ni miembros).</summary>
        public string ToTemp(string code)
        {
            if (string.IsNullOrEmpty(code)) return code;
            foreach (var kv in _renames)
                code = Regex.Replace(code, $@"(?<![&.\w]){Regex.Escape(kv.Key)}\b", kv.Value.Replace("$", "$$"),
                    RegexOptions.IgnoreCase);
            return code;
        }

        /// <summary>Devuelve los nombres reales en un mensaje de GeneXus.</summary>
        public string ToReal(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            foreach (var kv in _renames.OrderByDescending(r => r.Value.Length))
                text = Regex.Replace(text, Regex.Escape(kv.Value), kv.Key.Replace("$", "$$"), RegexOptions.IgnoreCase);
            return text;
        }

        /// <summary>Borra los grabados en una sola llamada; lo que quede se reintenta uno por uno.</summary>
        public void DeleteSaved()
        {
            if (_saved.Count == 0) return;
            var names = _saved.Select(a => a.Name).ToList();
            try
            {
                KBObject.Delete(_saved.Cast<KBObject>().ToList());
            }
            catch (Exception ex)
            {
                Log.Warn($"Borrado conjunto de atributos temporales incompleto: {ex.Message}");
            }

            try
            {
                foreach (var left in Find(names)) TryDelete(left);
            }
            catch (Exception ex)
            {
                Log.Warn($"No se pudo verificar el borrado de los atributos temporales: {ex.Message}");
            }
            _saved.Clear();
        }

        private List<GxAttribute> Find(IEnumerable<string> names)
        {
            var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            return GxAttribute.GetAll(_model).Where(a => wanted.Contains(a.Name)).ToList();
        }

        private static bool TryDelete(GxAttribute attr)
        {
            var name = attr.Name;
            try
            {
                attr.Delete();
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn($"No se pudo borrar el atributo temporal '{name}': {ex.Message}");
                return false;
            }
        }
    }
}
