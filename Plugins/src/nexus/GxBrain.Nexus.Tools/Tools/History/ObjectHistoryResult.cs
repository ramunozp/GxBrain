using Newtonsoft.Json;

namespace GxBrain.Nexus.Tools.Tools.History
{
    /// <summary>Respuesta de get_object_history. Con propiedades: el probador de tools lee "history" por reflexión.</summary>
    public sealed class ObjectHistoryResult
    {
        public string objectName { get; set; }
        public string objectType { get; set; }
        public string objectGuid { get; set; }
        public int historyCount { get; set; }
        public object history { get; set; }
        public int total { get; set; }
        public bool truncated { get; set; }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string message { get; set; }
    }
}
