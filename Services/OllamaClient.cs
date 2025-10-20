using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Simplz.Food.AI.Models;
using Simplz.Food.AI.Options;

namespace Simplz.Food.AI.Services;

public class OllamaClient
{
    private readonly HttpClient _httpClient;
    private readonly OllamaOptions _options;
    private readonly ILogger<OllamaClient> _logger;

    public OllamaClient(HttpClient httpClient, IOptions<OllamaOptions> options, ILogger<OllamaClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        if (_httpClient.BaseAddress is null && Uri.TryCreate(_options.Endpoint, UriKind.Absolute, out var baseUri))
        {
            _httpClient.BaseAddress = baseUri;
        }

        _httpClient.Timeout = TimeSpan.FromSeconds(_options.RequestTimeoutSeconds);
    }

    public async Task<float[]> CreateEmbeddingAsync(string input, CancellationToken cancellationToken = default)
    {
    var payload = new EmbeddingRequest(_options.EmbeddingModel, input);
        using var response = await _httpClient.PostAsJsonAsync("/api/embeddings", payload, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"Embedding request failed: {(int)response.StatusCode} {response.ReasonPhrase} - {error}");
        }

        var embeddingResponse = await response.Content.ReadFromJsonAsync<EmbeddingResponse>(cancellationToken: cancellationToken);
        if (embeddingResponse?.Embedding is null)
        {
            throw new InvalidOperationException("Ollama returned an empty embedding.");
        }

        return embeddingResponse.Embedding;
    }

    public async Task<string> GenerateAnswerAsync(string question, IReadOnlyList<ContextDocument> contexts, CancellationToken cancellationToken = default)
    {
        var prompt = BuildPrompt(question, contexts);
        var payload = new ChatRequest(
            _options.ChatModel,
            new[]
            {
                new ChatMessage("system", "You answer questions about food and nutrition using the provided dataset. Respond with concise, factual answers."),
                new ChatMessage("user", prompt)
            });

        using var response = await _httpClient.PostAsJsonAsync("/api/chat", payload, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"Chat request failed: {(int)response.StatusCode} {response.ReasonPhrase} - {error}");
        }

        var chatResponse = await response.Content.ReadFromJsonAsync<ChatResponse>(cancellationToken: cancellationToken);
        return chatResponse?.Message?.Content?.Trim() ?? string.Empty;
    }

    private static string BuildPrompt(string question, IReadOnlyList<ContextDocument> contexts)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Context snippets:");
        foreach (var context in contexts)
        {
            builder.AppendLine($"Source: {context.Source} (chunk {context.ChunkIndex}, score {context.Score:F3})");
            builder.AppendLine(context.Content);
            builder.AppendLine("---");
        }

        builder.AppendLine("Task: Use the context to answer the user's question. If the answer is unknown, say so.");
        builder.Append("Question: ").AppendLine(question);
        builder.AppendLine("Answer:");
        return builder.ToString();
    }

    private record EmbeddingRequest(string Model, string Prompt);

    private record EmbeddingResponse(float[] Embedding);

    private record ChatRequest(string Model, ChatMessage[] Messages, bool Stream = false);

    private record ChatResponse(ChatMessage Message);

    private record ChatMessage(string Role, string Content);
}
