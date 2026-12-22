using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Services;
using Artech.Packages.Patterns.Definition;
using Artech.Packages.Patterns.Engine;
using Artech.Packages.Patterns.Objects;
using GxBrain.Cortex.Context;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Patterns;

namespace GxBrain.Nexus.Tools.Context
{
    /// <summary>
    /// Implementación de <see cref="IPatternInfoReader"/>: para UN objeto (el que está en foco) determina si es
    /// generado por un patrón o padre de una instancia, reutilizando PatternAccess (solo lectura, sin Dirty)
    /// y PatternRoleMatcher. No recorre la KB entera. Debe ejecutarse en el hilo de UI (ver UiPatternInfoReader).
    /// </summary>
    public sealed class KbPatternInfoReader : IPatternInfoReader
    {
        private static readonly GxLogger Log = GxLogger.For<KbPatternInfoReader>();

        public PatternInfo Read(string name, string type)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var model = UIServices.KB?.CurrentKB?.DesignModel;
            if (model == null) return null;

            var access = new PatternAccess();
            foreach (var obj in access.FindObjectsByName(model, name, type))
            {
                var generated = ReadAsGenerated(access, model, obj);
                if (generated != null) return generated;
                var parent = ReadAsParent(access, model, obj);
                if (parent != null) return parent;
            }
            return null;
        }

        private static PatternInfo ReadAsGenerated(PatternAccess access, KBModel model, KBObject obj)
        {
            PatternDefinition def = null;
            bool isInstanceObject = false;
            try { isInstanceObject = InstanceManager.IsInstanceObject(obj, out def); }
            catch (Exception ex) { Log.Warn($"[Patterns][Contexto] IsInstanceObject('{obj.Name}') falló: {ex.Message}"); }

            PatternInstance inst = null;
            try { inst = InstanceManager.GetInstance(obj); }
            catch (Exception ex) { Log.Warn($"[Patterns][Contexto] GetInstance('{obj.Name}') falló: {ex.Message}"); }

            if (!isInstanceObject && inst == null) return null;

            var d = def ?? inst?.Definition;
            var parent = inst?.KBObject;
            var templates = PatternAccess.GetTemplates(d);
            var settingsTemplates = access.GetSettingsTemplates(model, d, templates);
            var rr = PatternRoleMatcher.Resolve(parent?.Name, PatternAccess.TypeName(obj), obj.Name, settingsTemplates, templates);
            return new PatternInfo(true, d?.Name, inst?.Name, parent?.Name, PatternAccess.TypeName(parent),
                rr.Roles.Count > 0 ? rr.Roles[0] : null, rr.Roles.Count > 0 ? rr.Source : null);
        }

        private static PatternInfo ReadAsParent(PatternAccess access, KBModel model, KBObject obj)
        {
            var objType = PatternAccess.TypeName(obj);
            foreach (var def in access.GetInstalledDefinitions())
            {
                if (def.ParentTypes != null && !def.ParentTypes.Any(t => string.Equals(t.Name, objType, StringComparison.OrdinalIgnoreCase)))
                    continue;
                PatternInstance inst = null;
                try { inst = PatternInstance.Get(obj, def.Id); }
                catch (Exception ex) { Log.Warn($"[Patterns][Contexto] PatternInstance.Get('{obj.Name}', {def.Name}) falló: {ex.Message}"); }
                if (inst == null) continue;

                var templates = PatternAccess.GetTemplates(def);
                var settingsTemplates = access.GetSettingsTemplates(model, def, templates);
                var items = new List<PatternGeneratedItem>();
                foreach (var g in inst.GeneratedObjects?.Where(o => o != null) ?? Enumerable.Empty<KBObject>())
                {
                    var rr = PatternRoleMatcher.Resolve(obj.Name, PatternAccess.TypeName(g), g.Name, settingsTemplates, templates);
                    items.Add(new PatternGeneratedItem(g.Name, PatternAccess.TypeName(g), rr.Roles.Count > 0 ? rr.Roles[0] : null));
                }
                return new PatternInfo(false, def.Name, inst.Name, obj.Name, objType, generatedObjects: items);
            }
            return null;
        }
    }
}
