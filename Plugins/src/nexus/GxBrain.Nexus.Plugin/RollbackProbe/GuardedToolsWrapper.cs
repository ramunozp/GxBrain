using System;
using System.Collections.Generic;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Validation.Rollback;

namespace GxBrain.Nexus.Plugin.RollbackProbe
{
    /// <summary>Deja de ejecutar tools cuando la prueba perdió su transacción.</summary>
    internal sealed class GuardedToolsWrapper : IGxToolsWrapper
    {
        private readonly IGxToolsWrapper _inner;
        private readonly Func<string> _blockReason;

        public GuardedToolsWrapper(IGxToolsWrapper inner, Func<string> blockReason)
        {
            _inner = inner;
            _blockReason = blockReason;
        }

        public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
        {
            var reason = _blockReason() ?? ValidationWriteGuard.Apply(toolName, parameters);
            return reason != null ? ToolResult.Fail(reason) : _inner.Invoke(toolName, parameters, session);
        }

        public IEnumerable<string> GetAvailableToolNames() => _inner.GetAvailableToolNames();
        public IEnumerable<ToolSchema> GetToolSchemas() => _inner.GetToolSchemas();
        public bool IsWriteTool(string toolName) => _inner.IsWriteTool(toolName);
        public IKbTool GetTool(string toolName) => _inner.GetTool(toolName);
    }
}
