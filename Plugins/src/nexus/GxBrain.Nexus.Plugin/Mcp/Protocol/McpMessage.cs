using System.Collections.Generic;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Plugin.Mcp.Protocol
{
    public class McpRequest
    {
        [JsonProperty("jsonrpc")] public string JsonRpc { get; set; } = "2.0";
        [JsonProperty("id")]      public object Id      { get; set; }
        [JsonProperty("method")]  public string Method  { get; set; }
        [JsonProperty("params")]  public object Params  { get; set; }
    }

    public class McpResponse
    {
        [JsonProperty("jsonrpc")]                              public string   JsonRpc { get; set; } = "2.0";
        [JsonProperty("id")]                                   public object   Id      { get; set; }
        [JsonProperty("result", NullValueHandling = NullValueHandling.Ignore)] public object Result { get; set; }
        [JsonProperty("error",  NullValueHandling = NullValueHandling.Ignore)] public McpError Error { get; set; }
    }

    public class McpError
    {
        [JsonProperty("code")]    public int    Code    { get; set; }
        [JsonProperty("message")] public string Message { get; set; }
    }

    public class McpToolListResult
    {
        [JsonProperty("tools")] public List<McpToolDefinition> Tools { get; set; } = new List<McpToolDefinition>();
    }

    public class McpToolDefinition
    {
        [JsonProperty("name")]        public string        Name        { get; set; }
        [JsonProperty("description")] public string        Description { get; set; }
        [JsonProperty("inputSchema")] public McpInputSchema InputSchema { get; set; }
    }

    public class McpInputSchema
    {
        [JsonProperty("type")]                                          public string                       Type       { get; set; } = "object";
        [JsonProperty("properties")]                                    public Dictionary<string, McpProperty> Properties { get; set; } = new Dictionary<string, McpProperty>();
        [JsonProperty("required", NullValueHandling = NullValueHandling.Ignore)] public List<string> Required { get; set; }
    }

    public class McpProperty
    {
        [JsonProperty("type")]                                          public string       Type        { get; set; }
        [JsonProperty("description", NullValueHandling = NullValueHandling.Ignore)] public string Description { get; set; }
        [JsonProperty("enum",        NullValueHandling = NullValueHandling.Ignore)] public List<string> Enum { get; set; }
    }

    public class McpToolCallParams
    {
        [JsonProperty("name")]      public string                       Name      { get; set; }
        [JsonProperty("arguments")] public Dictionary<string, object>   Arguments { get; set; }
    }

    public class McpToolCallResult
    {
        [JsonProperty("content")]                                       public List<McpContent> Content { get; set; } = new List<McpContent>();
        [JsonProperty("isError", NullValueHandling = NullValueHandling.Ignore)] public bool IsError { get; set; }
    }

    public class McpContent
    {
        [JsonProperty("type")] public string Type { get; set; } = "text";
        [JsonProperty("text")] public string Text { get; set; }
    }

    public class McpServerCapabilities
    {
        [JsonProperty("protocolVersion")] public string          ProtocolVersion { get; set; } = "2024-11-05";
        [JsonProperty("serverInfo")]      public McpServerInfo   ServerInfo      { get; set; }
        [JsonProperty("capabilities")]    public McpCapabilities Capabilities    { get; set; }
        [JsonProperty("instructions", NullValueHandling = NullValueHandling.Ignore)] public string Instructions { get; set; }
    }

    public class McpServerInfo
    {
        [JsonProperty("name")]    public string Name    { get; set; } = "GxBrain";
        [JsonProperty("version")] public string Version { get; set; } = "3.2";
    }

    public class McpCapabilities
    {
        [JsonProperty("tools")] public object Tools { get; set; } = new object();
    }
}
