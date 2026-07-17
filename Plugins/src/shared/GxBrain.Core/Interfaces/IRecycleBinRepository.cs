using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    public interface IRecycleBinRepository
    {
        void Save(string kbPath, string objectName, string objectType, string xpzBase64);
        IReadOnlyList<RecycleBinEntry> List(string kbPath);
        RecycleBinEntry GetForRestore(string kbPath, string objectName, string objectType);
        void MarkRestored(long id);
        int Empty(string kbPath);
    }
}
