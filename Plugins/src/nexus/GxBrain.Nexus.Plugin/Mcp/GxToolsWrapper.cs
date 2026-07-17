using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Logging;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Plugin.Mcp
{
    /// <summary>
    /// Expone el <see cref="ToolRegistry"/> de V3.1 como tools MCP. Split lectura/escritura por
    /// <see cref="IKbTool.IsReadOnly"/>: el server MCP solo ejecuta lectura directo; escritura se
    /// rechaza (propuesta/approval queda para el flujo de escritura, fuera de alcance).
    /// </summary>
    public class GxToolsWrapper : IGxToolsWrapper
    {
        private static readonly GxLogger Log = GxLogger.For<GxToolsWrapper>();

        private readonly ToolRegistry _registry;

        public GxToolsWrapper(ToolRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        public ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session)
        {
            if (string.IsNullOrWhiteSpace(toolName))
                return ToolResult.Fail("toolName no puede ser vacío.");

            var tool = _registry.Get(toolName);
            if (tool == null)
                return ToolResult.Fail($"Tool '{toolName}' no registrada. Disponibles: {_registry.Count}.");

            Log.Info($"[Sesión {session?.SessionId}] GxToolsWrapper.Invoke: '{toolName}'.");
            var readOnly = (IReadOnlyDictionary<string, object>)(parameters ?? new Dictionary<string, object>());
            return tool.Execute(session, readOnly);
        }

        public IEnumerable<string> GetAvailableToolNames()
        {
            return _registry.GetAll().Select(t => t.Name);
        }

        public IEnumerable<ToolSchema> GetToolSchemas()
        {
            return _registry.GetAll().Select(t => new ToolSchema
            {
                Name        = t.Name,
                Description = t.Description,
                Parameters  = t.Parameters
            });
        }

        public bool IsWriteTool(string toolName)
        {
            var tool = _registry.Get(toolName);
            return tool != null && !tool.IsReadOnly;
        }

        public IKbTool GetTool(string toolName)
        {
            return _registry.Get(toolName);
        }
    }
}
