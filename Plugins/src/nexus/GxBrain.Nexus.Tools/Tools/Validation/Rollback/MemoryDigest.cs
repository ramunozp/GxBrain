using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace GxBrain.Nexus.Tools.Tools.Validation.Rollback
{
    /// <summary>
    /// Lectura por reflexión de memorias internas de GeneXus. Lo que no se encuentra LANZA: el llamador lo
    /// anota como fallo, nunca como "vacío". Lógica pura.
    /// </summary>
    public static class MemoryDigest
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        public static object Member(object target, string name) => Member(target.GetType(), target, name);

        public static object StaticMember(Type type, string name) => Member(type, null, name);

        private static object Member(Type type, object target, string name)
        {
            var flags = Any | (target == null ? BindingFlags.Static : BindingFlags.Instance);
            for (var t = type; t != null; t = t.BaseType)
            {
                var field = t.GetField(name, flags);
                if (field != null) return field.GetValue(target);
                var property = t.GetProperty(name, flags | BindingFlags.DeclaredOnly);
                if (property != null) return property.GetValue(target);
            }
            throw new MissingMemberException(type.FullName, name);
        }

        /// <summary>Una entrada por clave del diccionario.</summary>
        public static void AddDictionary(KbSnapshot snapshot, string section, string prefix, object dictionary)
        {
            if (!(dictionary is IDictionary entries))
                throw new InvalidOperationException(prefix + " no es un diccionario.");
            snapshot.Add(section, prefix, "entradas " + entries.Count.ToString(CultureInfo.InvariantCulture));
            foreach (DictionaryEntry entry in entries)
                snapshot.Add(section, prefix + "[" + Text(entry.Key) + "]", Describe(entry.Value));
        }

        /// <summary>Tipo, campos simples y tamaño de las colecciones (un nivel).</summary>
        public static string Describe(object value)
        {
            if (value == null) return "null";
            if (IsSimple(value.GetType())) return Text(value);
            var parts = new List<string> { value.GetType().Name };
            if (value is ICollection own) parts.Add("cantidad=" + own.Count);
            for (var t = value.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .OrderBy(f => f.Name, StringComparer.Ordinal))
                {
                    var inner = field.GetValue(value);
                    if (inner is ICollection collection) parts.Add(field.Name + ".cantidad=" + collection.Count);
                    else if (inner == null || IsSimple(inner.GetType())) parts.Add(field.Name + "=" + Text(inner));
                }
            return string.Join("; ", parts);
        }

        private static bool IsSimple(Type type)
            => type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(Guid)
               || type == typeof(DateTime) || type == typeof(decimal);

        private static string Text(object value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    }
}
