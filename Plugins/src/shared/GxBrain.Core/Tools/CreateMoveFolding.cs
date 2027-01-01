using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;

namespace GxBrain.Core.Tools
{
    /// <summary>Movimiento plegado: su posición original en el plan y la acción.</summary>
    public sealed class FoldedMove
    {
        public FoldedMove(int index, ToolCallEntry move)
        {
            Index = index;
            Move = move;
        }

        public int Index { get; }
        public ToolCallEntry Move { get; }
    }

    /// <summary>
    /// create_object + move_object_to_folder del mismo objeto nuevo → una sola creación en el destino (un solo
    /// guardado, sin deshacer del movimiento). No modifica las acciones recibidas.
    /// </summary>
    public static class CreateMoveFolding
    {
        private const string Move = "move_object_to_folder";

        public static (List<ToolCallEntry> Actions, List<FoldedMove> Folded) Fold(IList<ToolCallEntry> actions)
        {
            var result = actions.ToList();
            var folded = new List<FoldedMove>();
            for (int j = 0; j < actions.Count; j++)
            {
                if (!Is(actions[j], Move)) continue;
                var name = Read(actions[j], "objectName");
                var target = Read(actions[j], "targetFolder");
                if (name == null || target == null) continue;
                int i = CreationOf(actions, j, name, Read(actions[j], "objectType"));
                if (i < 0 || !CanFold(actions, i, j, name, target)) continue;
                // Ya trae destino propio (o ya se plegó otro movimiento).
                if (ContainerPath.DestinationOf(result[i]) != null) continue;

                var pars = new Dictionary<string, object>(result[i].Parameters) { ["targetFolder"] = target };
                result[i] = new ToolCallEntry { Tool = result[i].Tool, Parameters = pars };
                folded.Add(new FoldedMove(j, actions[j]));
            }
            var moved = new HashSet<ToolCallEntry>(folded.Select(f => f.Move));
            result.RemoveAll(moved.Contains);
            return (result, folded);
        }

        // Índice de la única creación anterior compatible con el movimiento; -1 si no hay o es dudosa.
        private static int CreationOf(IList<ToolCallEntry> actions, int before, string name, string type)
        {
            int found = -1;
            for (int i = 0; i < before; i++)
            {
                if (!ActionTarget.CreatesObject(actions[i]) || !Same(ActionTarget.NameOf(actions[i]), name)) continue;
                var created = ActionTarget.TypeOf(actions[i]);
                if (type != null && !Same(ActionTarget.SdkTypeName(created), ActionTarget.SdkTypeName(type))) continue;
                if (found >= 0) return -1;
                found = i;
            }
            return found >= 0 && !Same(Read(actions[found], "temporary"), bool.TrueString) ? found : -1;
        }

        // Entre la creación y el movimiento no se toca la ubicación del objeto ni aparece el destino.
        private static bool CanFold(IList<ToolCallEntry> actions, int create, int move, string name, string target)
        {
            var segments = new HashSet<string>(ContainerPath.Segments(target), StringComparer.OrdinalIgnoreCase);
            for (int k = create + 1; k < move; k++)
            {
                var a = actions[k];
                var other = ActionTarget.NameOf(a);
                if (Same(other, name) && (Is(a, Move) || Is(a, "rename_object") || Is(a, "delete_object"))) return false;
                if (ActionTarget.CreatesObject(a) && other != null && segments.Contains(other)) return false;
                if (Read(a, "newObjectName") is string renamed && segments.Contains(renamed)) return false;
            }
            return true;
        }

        private static bool Is(ToolCallEntry action, string tool) => Same(ToolNameNormalizer.Normalize(action?.Tool), tool);

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string Read(ToolCallEntry action, string key)
        {
            if (action?.Parameters == null || !action.Parameters.TryGetValue(key, out var v)) return null;
            var s = v?.ToString()?.Trim();
            return string.IsNullOrEmpty(s) ? null : s;
        }
    }
}
