using System.Text.Json.Serialization;

namespace Simplz.Food.AI.Models.Mcp;

public class McpError
{
    public McpError(int code, string message)
    {
        Code = code;
        Message = message;
    }

    [JsonPropertyName("code")]
    public int Code { get; }

    [JsonPropertyName("message")]
    public string Message { get; }
}
