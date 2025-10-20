using System.Text.Json.Serialization;

namespace Simplz.Food.AI.Models.Mcp;

public class McpResourceDescriptor
{
    [JsonPropertyName("uri")]
    public string Uri { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; init; } = string.Empty;
}
