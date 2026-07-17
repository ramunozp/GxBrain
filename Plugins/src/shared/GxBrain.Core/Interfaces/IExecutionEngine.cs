using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    public interface IExecutionEngine
    {
        ExecuteResult Execute(SessionContext session, IEnumerable<ToolCallEntry> actions);
    }
}
