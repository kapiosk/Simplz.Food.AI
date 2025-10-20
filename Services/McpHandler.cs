using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Simplz.Food.AI.Models;
using Simplz.Food.AI.Models.Mcp;

namespace Simplz.Food.AI.Services;

public class McpHandler
{
    private readonly QueryService _queryService;
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly ILogger<McpHandler> _logger;

    public McpHandler(QueryService queryService, SqliteConnectionFactory connectionFactory, ILogger<McpHandler> logger)
    {
        _queryService = queryService;
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task<McpResponse> HandleAsync(McpRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return request.Method switch
            {
                "ping" => CreateResult(request, new { status = "ok" }),
                "initialize" => CreateResult(request, new { protocolVersion = "0.1", serverInfo = new { name = "Simplz.Food.AI", version = "0.1" } }),
                "list_tools" => await HandleListToolsAsync(request, cancellationToken),
                "call_tool" => await HandleCallToolAsync(request, cancellationToken),
                "list_resources" => await HandleListResourcesAsync(request, cancellationToken),
                "read_resource" => await HandleReadResourceAsync(request, cancellationToken),
                _ => CreateError(request, -32601, $"Unknown MCP method '{request.Method}'.")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process MCP request {Method}.", request.Method);
            return CreateError(request, -32000, ex.Message);
        }
    }

    private static McpResponse CreateResult(McpRequest request, object result) => new()
    {
        Id = request.Id,
        Result = result
    };

    private static McpResponse CreateError(McpRequest request, int code, string message) => new()
    {
        Id = request.Id,
        Error = new McpError(code, message)
    };

    private Task<McpResponse> HandleListToolsAsync(McpRequest request, CancellationToken cancellationToken)
    {
        var tools = new[]
        {
            new McpToolDescriptor
            {
                Name = "query",
                Description = "Query the food dataset using natural language and retrieve LLM-composed answers.",
                InputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        question = new { type = "string", description = "The user question." },
                        limit = new { type = "integer", minimum = 1, maximum = 20, description = "Maximum number of context chunks." }
                    },
                    required = new[] { "question" }
                }
            }
        };

        return Task.FromResult(CreateResult(request, new { tools }));
    }

    private async Task<McpResponse> HandleCallToolAsync(McpRequest request, CancellationToken cancellationToken)
    {
        if (request.Params is null)
        {
            return CreateError(request, -32602, "Missing params for call_tool.");
        }

        var root = request.Params.Value;
        if (!root.TryGetProperty("name", out var nameElement))
        {
            return CreateError(request, -32602, "call_tool params must include 'name'.");
        }

        var toolName = nameElement.GetString();
        if (!string.Equals(toolName, "query", StringComparison.OrdinalIgnoreCase))
        {
            return CreateError(request, -32601, $"Unknown tool '{toolName}'.");
        }

        if (!root.TryGetProperty("arguments", out var argumentsElement))
        {
            return CreateError(request, -32602, "call_tool requires 'arguments'.");
        }

        var question = argumentsElement.TryGetProperty("question", out var questionElement)
            ? questionElement.GetString()
            : null;
        var limit = argumentsElement.TryGetProperty("limit", out var limitElement) && limitElement.TryGetInt32(out var parsedLimit)
            ? parsedLimit
            : 5;

        if (string.IsNullOrWhiteSpace(question))
        {
            return CreateError(request, -32602, "Tool 'query' requires a non-empty question.");
        }

        var result = await _queryService.QueryAsync(question!, limit, cancellationToken);
        return CreateResult(request, new
        {
            answer = result.Answer,
            contexts = result.Contexts.Select(c => new
            {
                c.DocumentId,
                c.Source,
                c.ChunkIndex,
                Score = c.Score,
                Preview = c.Content
            }).ToArray()
        });
    }

    private async Task<McpResponse> HandleListResourcesAsync(McpRequest request, CancellationToken cancellationToken)
    {
        await using var connection = _connectionFactory.CreateConnection(loadExtensions: false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT source FROM documents ORDER BY source";

        var resources = new List<McpResourceDescriptor>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var source = reader.GetString(0);
            resources.Add(new McpResourceDescriptor
            {
                Uri = $"doc://{source}",
                Name = source,
                Description = "Imported CSV chunks"
            });
        }

        return CreateResult(request, new { resources });
    }

    private async Task<McpResponse> HandleReadResourceAsync(McpRequest request, CancellationToken cancellationToken)
    {
        if (request.Params is null || !request.Params.Value.TryGetProperty("uri", out var uriElement))
        {
            return CreateError(request, -32602, "read_resource requires a 'uri' parameter.");
        }

        var uri = uriElement.GetString();
        if (string.IsNullOrWhiteSpace(uri))
        {
            return CreateError(request, -32602, "Resource URI cannot be empty.");
        }

        var (source, chunkIndex) = ParseResourceUri(uri);
        if (source is null)
        {
            return CreateError(request, -32602, "Invalid resource URI.");
        }

        await using var connection = _connectionFactory.CreateConnection(loadExtensions: false);
        await using var command = connection.CreateCommand();
        if (chunkIndex is null)
        {
            command.CommandText = "SELECT content FROM documents WHERE source = $source ORDER BY chunk_index LIMIT 20";
            command.Parameters.AddWithValue("$source", source);
        }
        else
        {
            command.CommandText = "SELECT content FROM documents WHERE source = $source AND chunk_index = $chunk";
            command.Parameters.AddWithValue("$source", source);
            command.Parameters.AddWithValue("$chunk", chunkIndex.Value);
        }

        var snippets = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            snippets.Add(reader.GetString(0));
        }

        if (snippets.Count == 0)
        {
            return CreateError(request, -32004, "Resource not found.");
        }

        return CreateResult(request, new { contents = snippets });
    }

    private static (string? source, int? chunkIndex) ParseResourceUri(string uri)
    {
        if (!uri.StartsWith("doc://", StringComparison.OrdinalIgnoreCase))
        {
            return (null, null);
        }

        var payload = uri.Substring("doc://".Length);
        var parts = payload.Split('#', 2, StringSplitOptions.RemoveEmptyEntries);
        var source = parts[0];
        int? chunk = null;

        if (parts.Length == 2 && int.TryParse(parts[1], out var parsed))
        {
            chunk = parsed;
        }

        return (source, chunk);
    }
}
