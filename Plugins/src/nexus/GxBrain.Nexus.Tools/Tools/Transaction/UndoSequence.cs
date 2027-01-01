using System;
using System.Collections.Generic;

namespace GxBrain.Nexus.Tools.Tools.Transaction
{
    /// <summary>Ejecuta acciones de deshacer en orden inverso; una que falla no impide las demás.</summary>
    public static class UndoSequence
    {
        public static void RunReversed(IReadOnlyList<Action> actions, Action<Exception> onError)
        {
            for (int i = actions.Count - 1; i >= 0; i--)
            {
                try { actions[i]?.Invoke(); }
                catch (Exception ex) { onError(ex); }
            }
        }
    }
}
