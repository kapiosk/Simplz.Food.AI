using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Simplz.Food.AI.Models;
using Simplz.Food.AI.Options;

namespace Simplz.Food.AI.Services;

public class QueryService
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly OllamaClient _ollamaClient;
    private readonly SqliteOptions _sqliteOptions;
    private readonly ILogger<QueryService> _logger;

    public QueryService(
        SqliteConnectionFactory connectionFactory,
        OllamaClient ollamaClient,
        IOptions<SqliteOptions> sqliteOptions,
        ILogger<QueryService> logger)
    {
        _connectionFactory = connectionFactory;
        _ollamaClient = ollamaClient;
        _sqliteOptions = sqliteOptions.Value;
        _logger = logger;
    }

    public async Task<QueryResponse> QueryAsync(string question, int limit, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            throw new ArgumentException("Question cannot be empty.", nameof(question));
        }

        limit = Math.Clamp(limit, 1, 20);

        var embedding = await _ollamaClient.CreateEmbeddingAsync(question, cancellationToken);
        if (embedding.Length != _sqliteOptions.EmbeddingDimensions)
        {
            throw new InvalidOperationException($"Embedding dimension mismatch. Expected {_sqliteOptions.EmbeddingDimensions} but received {embedding.Length}.");
        }

        await using var connection = _connectionFactory.CreateConnection();
        var contexts = await FetchContextsAsync(connection, embedding, limit, cancellationToken);

        string answer;
        if (contexts.Count == 0)
        {
            answer = "I could not find relevant data for that question in the current index.";
        }
        else
        {
            try
            {
                answer = await _ollamaClient.GenerateAnswerAsync(question, contexts, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Ollama answer generation failed; returning context snippets only.");
                answer = "Unable to generate an answer at this time.";
            }
        }

        return new QueryResponse
        {
            Answer = answer,
            Contexts = contexts
        };
    }

    private static async Task<List<ContextDocument>> FetchContextsAsync(SqliteConnection connection, float[] embedding, int limit, CancellationToken cancellationToken)
    {
        var contexts = new List<ContextDocument>(capacity: limit);

            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT d.id,
                       d.source,
                       d.chunk_index,
                       d.content,
                       vec_distance_cosine(doc_embeddings.embedding, vec_f32($embedding)) AS score
                FROM doc_embeddings
                JOIN documents d ON d.id = doc_embeddings.rowid
                ORDER BY score ASC
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$embedding", EmbeddingUtilities.ToJson(embedding));
        command.Parameters.AddWithValue("$limit", limit);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var documentId = reader.GetInt64(0);
            var source = reader.GetString(1);
            var chunkIndex = reader.GetInt32(2);
            var content = reader.GetString(3);
            var score = reader.GetDouble(4);

            contexts.Add(new ContextDocument(documentId, source, chunkIndex, score, content));
        }

        return contexts;
    }
}
