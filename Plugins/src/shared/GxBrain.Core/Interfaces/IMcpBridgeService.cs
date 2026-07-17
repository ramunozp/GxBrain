using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    public interface IMcpBridgeService
    {
        AgentMessage ProcessRequest(SessionContext session, string prompt, string model = null, bool bypassCache = false);
        void Stop();
    }
}
