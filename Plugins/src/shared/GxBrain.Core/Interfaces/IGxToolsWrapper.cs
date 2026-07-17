using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    public interface IGxToolsWrapper
    {
        ToolResult Invoke(string toolName, Dictionary<string, object> parameters, SessionContext session);
        IEnumerable<string> GetAvailableToolNames();
        IEnumerable<ToolSchema> GetToolSchemas();
        bool IsWriteTool(string toolName);
        IKbTool GetTool(string toolName);
    }
}
