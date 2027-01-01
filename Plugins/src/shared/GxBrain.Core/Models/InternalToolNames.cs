using System;
using System.Collections.Generic;

namespace GxBrain.Core.Models
{
    /// <summary>
    /// Tools INTERNAS: registradas en el ToolRegistry y invocables con IGxToolsWrapper.Invoke (p. ej. desde
    /// el DryRun), pero ocultas al modelo: no salen en tools/list, ni en las listas de lectura/escritura
    /// del coordinador, ni se pueden llamar por MCP tools/call.
    /// </summary>
    public static class InternalToolNames
    {
        public const string CopyVariables = "copy_variables";
        public const string BuildTransaction = "build_transaction";
        public const string DeleteObjects = "delete_objects";

        private static readonly HashSet<string> Names =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { CopyVariables, BuildTransaction, DeleteObjects,
              GxBrain.Core.Tools.DryRunSupport.ValidateInMemory, GxBrain.Core.Tools.DryRunSupport.DeleteTemporaries, GxBrain.Core.Tools.DryRunSupport.BatchScope };

        public static bool IsInternal(string toolName) =>
            !string.IsNullOrWhiteSpace(toolName) && Names.Contains(toolName.Trim());
    }
}
