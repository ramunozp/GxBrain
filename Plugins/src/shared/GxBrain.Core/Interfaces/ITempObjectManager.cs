using System;
using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    public interface ITempObjectManager
    {
        void RegisterTempObject(SessionContext session, string objectName, string objectType);
        bool IsTempObject(SessionContext session, string objectName, string objectType);
        void CommitTempObject(SessionContext session, string objectName, string objectType);
        void DiscardTempObject(SessionContext session, string objectName, string objectType);
        void DiscardAllTempObjects(SessionContext session);
        IReadOnlyList<(string objectName, string objectType)> GetTempObjects(SessionContext session);
    }
}
