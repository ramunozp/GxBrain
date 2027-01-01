using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>Carpeta o módulo de la KB, con los nombres de sus contenedores (del más externo al directo).</summary>
    public sealed class ContainerCandidate<T>
    {
        public ContainerCandidate(T item, string name, bool isModule, IList<string> ancestors)
        {
            Item = item;
            Name = name;
            IsModule = isModule;
            Ancestors = ancestors ?? new List<string>();
        }

        public T Item { get; }
        public string Name { get; }
        public bool IsModule { get; }
        public IList<string> Ancestors { get; }
        public string FullPath => string.Join(".", Ancestors.Concat(new[] { Name }));
    }

    /// <summary>Lógica pura de destinos "Modulo" / "Modulo.SubModulo" en los parámetros de las acciones.</summary>
    public static class ContainerPath
    {
        public const string RootName = "Root Module";

        // Parámetros con destino: los de create_object/create_subtype_group. 'targetFolder' es el de
        // move_object_to_folder y el que deja el plegado de un movimiento en la creación.
        private static readonly string[] CreateKeys = { "folder", "module", "targetFolder" };

        public static bool IsRoot(string path)
            => string.Equals(path?.Trim(), RootName, StringComparison.OrdinalIgnoreCase);

        public static List<string> Segments(string path)
            => (path ?? string.Empty).Split('.').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

        public static string Leaf(string path) => Segments(path).LastOrDefault();

        /// <summary>Destino indicado al crear (carpeta, módulo o movimiento plegado), o null.</summary>
        public static string DestinationOf(ToolCallEntry create)
            => CreateKeys.Select(k => Read(create, k)).FirstOrDefault(v => v != null);

        /// <summary>
        /// Candidatos que corresponden a la ruta. Ninguno = no existe; más de uno = ambigua.
        /// 'within' (ruta completa de un contenedor) limita a lo que está dentro de él.
        /// </summary>
        public static List<ContainerCandidate<T>> Find<T>(string path, IEnumerable<ContainerCandidate<T>> candidates,
            string within = null)
        {
            var segments = Segments(path);
            if (segments.Count > 1 && IsRoot(segments[0])) segments.RemoveAt(0);
            if (segments.Count == 0) return new List<ContainerCandidate<T>>();
            var parents = segments.Take(segments.Count - 1).ToList();
            var scope = Segments(within);

            var matches = candidates.Where(c => Same(c.Name, segments[segments.Count - 1])
                    && c.Ancestors.Count >= parents.Count
                    && c.Ancestors.Skip(c.Ancestors.Count - parents.Count).SequenceEqual(parents, StringComparer.OrdinalIgnoreCase)
                    && c.Ancestors.Take(scope.Count).SequenceEqual(scope, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (matches.Count < 2) return matches;

            // La ruta escrita desde la raíz gana a una coincidencia más profunda.
            var exact = matches.Where(c => c.Ancestors.Count == scope.Count + parents.Count).ToList();
            if (exact.Count > 0) matches = exact;
            var modules = matches.Where(c => c.IsModule).ToList();
            return modules.Count == 1 ? modules : matches;
        }

        /// <summary>
        /// Nombres de destino que tienen que existir ya en la KB: los que el plan no crea. Al crear, el
        /// contenedor debe crearse en una acción ANTERIOR; un movimiento admite cualquier posición.
        /// </summary>
        public static List<string> DestinationsToCheck(IList<ToolCallEntry> actions)
        {
            var result = new List<string>();
            if (actions == null) return result;
            var all = ActionTarget.NamesCreatedByPlan(actions);
            var earlier = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in actions)
            {
                bool creates = ActionTarget.CreatesObject(a);
                var paths = new List<string>();
                HashSet<string> available = null;
                if (creates)
                {
                    paths.AddRange(CreateKeys.Select(k => Read(a, k)).Where(v => v != null));
                    available = earlier;
                }
                else if (Same(ToolNameNormalizer.Normalize(a?.Tool), "move_object_to_folder") && Read(a, "targetFolder") is string t)
                {
                    paths.Add(t);
                    available = all;
                }
                foreach (var path in paths.Where(p => !IsRoot(p)))
                    foreach (var segment in Segments(path))
                        if (!IsRoot(segment) && !available.Contains(segment)
                            && !result.Contains(segment, StringComparer.OrdinalIgnoreCase))
                            result.Add(segment);
                if (creates && ActionTarget.NameOf(a) is string name) earlier.Add(name);
            }
            return result;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string Read(ToolCallEntry action, string key)
        {
            if (action?.Parameters == null || !action.Parameters.TryGetValue(key, out var v)) return null;
            var s = v?.ToString()?.Trim();
            return string.IsNullOrEmpty(s) ? null : s;
        }
    }
}
