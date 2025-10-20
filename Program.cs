using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Simplz.Food.AI.Models;
using Simplz.Food.AI.Models.Mcp;
using Simplz.Food.AI.Options;
using Simplz.Food.AI.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

builder.Services.Configure<SqliteOptions>(builder.Configuration.GetSection("Sqlite"));
builder.Services.Configure<OllamaOptions>(builder.Configuration.GetSection("Ollama"));
builder.Services.Configure<IngestionOptions>(builder.Configuration.GetSection("Ingestion"));

builder.Services.AddSingleton<SqliteConnectionFactory>();
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddSingleton<DocumentIngestor>();
builder.Services.AddSingleton<QueryService>();
builder.Services.AddSingleton<McpHandler>();

builder.Services.AddHttpClient<OllamaClient>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

using (var scope = app.Services.CreateScope())
{
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    await initializer.InitializeAsync();

    var ingestionOptions = scope.ServiceProvider.GetRequiredService<IOptions<IngestionOptions>>();
    var ingestor = scope.ServiceProvider.GetRequiredService<DocumentIngestor>();
    await ingestor.EnsureIngestedAsync(ingestionOptions.Value.RebuildOnStartup, CancellationToken.None);
}

app.MapGet("/healthz", () => Results.Ok(new { status = "ready" }));

app.MapPost("/ingest", async ([FromQuery] bool? force, DocumentIngestor ingestor, CancellationToken cancellationToken) =>
{
    var result = await ingestor.EnsureIngestedAsync(force ?? false, cancellationToken);
    return Results.Ok(result);
});

app.MapPost("/query", async ([FromBody] QueryRequest request, QueryService queryService, CancellationToken cancellationToken) =>
{
    if (request is null || string.IsNullOrWhiteSpace(request.Question))
    {
        return Results.BadRequest(new { error = "The question field is required." });
    }

    var limit = request.Limit ?? 5;
    var response = await queryService.QueryAsync(request.Question, limit, cancellationToken);
    return Results.Ok(response);
});

app.MapPost("/mcp", async ([FromBody] McpRequest request, McpHandler handler, CancellationToken cancellationToken) =>
{
    if (request is null)
    {
        return Results.BadRequest(new { error = "Request body is required." });
    }

    var response = await handler.HandleAsync(request, cancellationToken);
    return Results.Ok(response);
});

app.Run();
