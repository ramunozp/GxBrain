using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    public interface IDiffBuilder
    {
        IEnumerable<DiffResult> Build(SessionContext session, IEnumerable<ToolCallEntry> actions);
    }
}
