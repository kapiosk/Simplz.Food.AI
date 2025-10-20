using System.Text.Json.Serialization;

namespace Simplz.Food.AI.Models.Mcp;

public class McpToolDescriptor
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; init; } = string.Empty;

    [JsonPropertyName("input_schema")]
    public object InputSchema { get; init; } = new { };
}
