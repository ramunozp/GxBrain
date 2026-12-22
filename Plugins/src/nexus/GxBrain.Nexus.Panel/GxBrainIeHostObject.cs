using System;
using System.Runtime.InteropServices;
using GxBrain.Logging;
using Newtonsoft.Json.Linq;

namespace GxBrain.Nexus.Panel
{
    [ComVisible(true)]
    public class GxBrainIeHostObject
    {
        private static readonly GxLogger Log = GxLogger.For<GxBrainIeHostObject>();

        public Action<string> OnProcessMessage { get; set; }

        public void ProcessMessage(string json)
        {
            try
            {
                var msg = JObject.Parse(json);
                var type = (string)msg["type"];
                Log.Debug("[IeHost] ProcessMessage type=" + type);

                switch (type)
                {
                    case "htmlReady":
                    case "getModels":
                    case "init":
                    case "log":
                        OnProcessMessage?.Invoke(json);
                        break;
                    case "sendPrompt":
                    case "setModel":
                    case "setReasoningEffort":
                    case "stopPrompt":
                    case "confirmPlan":
                    case "confirmPhasePlan":
                    case "confirmDocsSections":
                    case "cancelPlan":
                    case "saveApiKey":
                    case "saveSettings":
                    case "checkAuth":
                    case "newSession":
                    case "getModel":
                    case "getServeAuth":
                    case "loginStart":
                    case "loginLogout":
                    case "loginRefresh":
                    case "loginCopyCode":
                    case "openExternalUrl":
                    case "chatStarted":
                    case "chatReset":
                        OnProcessMessage?.Invoke(json);
                        break;
                    default:
                        Log.Warn("[IeHost] ProcessMessage tipo desconocido: " + type);
                        break;
                }
            }
            catch (Exception ex) { Log.Warn("[IeHost] ProcessMessage error: " + ex.Message); }
        }
    }
}
