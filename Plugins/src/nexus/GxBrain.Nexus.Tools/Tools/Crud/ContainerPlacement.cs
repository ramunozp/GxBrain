using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;

namespace GxBrain.Nexus.Tools.Tools.Crud
{
    /// <summary>Resuelve el módulo/carpeta destino en la KB y lo asigna a un objeto antes de guardarlo.</summary>
    internal static class ContainerPlacement
    {
        /// <summary>
        /// Destino pedido en los parámetros ('module', 'folder' o 'targetFolder'). Devuelve el error o null;
        /// 'container' queda null si no se pidió ninguno.
        /// </summary>
        public static string Resolve(KBModel model, IReadOnlyDictionary<string, object> pars, out KBObject container)
        {
            container = null;
            var module = Read(pars, "module");
            var folder = Read(pars, "folder");
            var target = Read(pars, "targetFolder");
            if (module == null && folder == null && target == null) return null;

            var candidates = Candidates(model);
            if (module == null && folder == null)
                return Pick(model, target, candidates, null, "Carpeta/módulo", out container);

            string within = null;
            if (module != null)
            {
                var error = Pick(model, module, candidates.Where(c => c.IsModule), null, "Módulo", out container);
                if (error != null)
                    return candidates.Any(c => !c.IsModule && Same(c.Name, ContainerPath.Leaf(module)))
                        ? $"'{module}' es una carpeta, no un módulo: usa el parámetro 'folder'."
                        : error;
                var moduleId = container.Guid;
                var found = candidates.FirstOrDefault(c => c.Item.Guid == moduleId);
                within = found?.FullPath;
            }
            if (folder != null)
                return Pick(model, folder, candidates.Where(c => !c.IsModule), within, "Carpeta", out container);
            return null;
        }

        /// <summary>Asigna el destino resuelto (null = no cambia nada).</summary>
        public static void Assign(KBObject obj, KBObject container)
        {
            if (container == null) return;
            // Module → obj.Module; Folder → obj.Parent.
            if (container is Module module) obj.Module = module;
            else obj.Parent = container;
        }

        private static string Pick(KBModel model, string path, IEnumerable<ContainerCandidate<KBObject>> candidates,
            string within, string label, out KBObject container)
        {
            container = null;
            if (ContainerPath.IsRoot(path))
            {
                container = Module.GetRoot(model);
                return null;
            }
            var matches = ContainerPath.Find(path, candidates, within);
            if (matches.Count == 0)
                return $"{label} '{path}' no encontrado en la KB{(within == null ? "" : $" dentro de '{within}'")}. " +
                       "Usa uno existente o créalo en una acción anterior del plan (create_object Module/Folder).";
            if (matches.Count > 1)
                return $"{label} '{path}' es ambiguo: {string.Join(", ", matches.Select(m => m.FullPath))}. Indica la ruta completa.";
            container = matches[0].Item;
            return null;
        }

        private static List<ContainerCandidate<KBObject>> Candidates(KBModel model)
        {
            var list = new List<ContainerCandidate<KBObject>>();
            foreach (var o in KbLookup.OfTypes(model, "Module", "Folder"))
            {
                var type = o.TypeDescriptor?.Name;
                if (type != "Module" && type != "Folder") continue;
                if (o is Module m && m.IsRoot) continue;
                list.Add(new ContainerCandidate<KBObject>(o, o.Name, o is Module, Ancestors(o)));
            }
            return list;
        }

        private static List<string> Ancestors(KBObject obj)
        {
            var names = new List<string>();
            var seen = new HashSet<Guid> { obj.Guid };
            for (var p = obj.Parent; p != null && seen.Add(p.Guid); p = p.Parent)
            {
                if (p is Module m && m.IsRoot) break;
                names.Insert(0, p.Name);
            }
            return names;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string Read(IReadOnlyDictionary<string, object> pars, string key)
        {
            if (pars == null || !pars.TryGetValue(key, out var v)) return null;
            var s = v?.ToString()?.Trim();
            return string.IsNullOrEmpty(s) ? null : s;
        }
    }
}
