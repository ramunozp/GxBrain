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
        private readonly KbWriteCounter _kbWrites;
        private readonly Func<bool> _readOnly;

        /// <param name="readOnly">Devuelve true mientras esté activado solo lectura: entonces toda tool que no esté en
        /// <see cref="ReadOnlyToolPolicy"/> se rechaza sin ejecutarse. Null = sin restricción (comportamiento anterior).</param>
        public GxToolsWrapper(ToolRegistry registry, KbWriteCounter kbWrites = null, Func<bool> readOnly = null)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _kbWrites = kbWrites;
            _readOnly = readOnly;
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

            // Solo lectura: regla única en ReadOnlyToolPolicy. Se rechaza antes de ejecutar; no cuenta como escritura.
            if (_readOnly != null && _readOnly())
            {
                var denied = ReadOnlyToolPolicy.Check(toolName, readOnly);
                if (denied != null)
                {
                    Log.Warn($"[ReadOnly] '{toolName}' rechazada con solo lectura activado: {denied}.");
                    return ToolResult.Fail(ReadOnlyToolPolicy.BlockedMessage(toolName, denied));
                }
            }

            var isWrite = !tool.IsReadOnly && !McpContextGate.IsReadOnlyCall(toolName, parameters);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            ToolResult result = null;
            try
            {
                result = tool.Execute(session, readOnly);
                return result;
            }
            finally
            {
                // Sin resultado (excepción) el estado de la KB es incierto: también cuenta como escritura.
                if (isWrite && (result == null || result.Success)) _kbWrites?.Increment();
                Log.Info($"[Perf] tool={toolName} ms={sw.ElapsedMilliseconds} ok={result?.Success ?? false}");
            }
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
