using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Crud
{
    /// <summary>Resultado de borrar un grupo: lo borrado (y si quedó en la papelera), lo que sigue y el error.</summary>
    public sealed class GroupDeleteOutcome<T>
    {
        public List<(T Target, bool Recycled)> Deleted { get; } = new List<(T, bool)>();
        public List<T> Remaining { get; } = new List<T>();
        public string Error { get; set; }
    }

    /// <summary>Pasos del borrado conjunto: papelera de cada objeto, cierre de pestañas y una sola operación.</summary>
    public static class GroupDelete
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(GroupDelete));

        public static GroupDeleteOutcome<T> Run<T>(IReadOnlyList<T> targets, Func<T, bool> backup, Action<T> closeTabs,
            Action<IReadOnlyList<T>> delete, Func<T, bool> stillExists, Action closeDeleted,
            Func<Exception, string> describe)
        {
            var outcome = new GroupDeleteOutcome<T>();
            // Todas las copias antes de borrar nada.
            var recycled = targets.Select(backup).ToList();
            foreach (var target in targets) closeTabs(target);
            try { delete(targets); }
            catch (Exception ex)
            {
                Log.Error("El borrado conjunto falló.", ex);
                outcome.Error = describe(ex);
            }
            closeDeleted();

            for (int i = 0; i < targets.Count; i++)
            {
                if (Exists(targets[i], stillExists)) outcome.Remaining.Add(targets[i]);
                else outcome.Deleted.Add((targets[i], recycled[i]));
            }
            if (outcome.Error == null && outcome.Remaining.Count > 0)
                outcome.Error = $"GeneXus no borró: {string.Join(", ", outcome.Remaining)}.";
            return outcome;
        }

        // Si no se puede comprobar se da por borrado: así queda registrado el deshacer (restaurar es inocuo).
        private static bool Exists<T>(T target, Func<T, bool> stillExists)
        {
            try { return stillExists(target); }
            catch (Exception ex)
            {
                Log.Warn($"No se pudo comprobar si '{target}' sigue en la KB: {ex.Message}");
                return false;
            }
        }
    }
}
