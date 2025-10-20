using System.Text.Json;
using System.Text.Json.Serialization;

namespace Simplz.Food.AI.Models.Mcp;

public class McpRequest
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; set; } = "2.0";

    [JsonPropertyName("method")]
    public string Method { get; set; } = string.Empty;

    [JsonPropertyName("params")]
    public JsonElement? Params { get; set; }

    [JsonPropertyName("id")]
    public JsonElement? Id { get; set; }
}
