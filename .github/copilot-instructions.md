# Copilot Instructions
## System Overview
- Entry point `Program.cs` wires ASP.NET Core minimal APIs: `/healthz`, `/ingest`, `/query`, and the JSON-RPC `/mcp` surface.
- Services registered as singletons keep shared state: `SqliteConnectionFactory`, `DatabaseInitializer`, `DocumentIngestor`, `QueryService`, `McpHandler`, plus `HttpClient` for `OllamaClient`.
- Startup block initializes SQLite, loads the `sqlite-vec` extension, and triggers ingestion if `Ingestion:RebuildOnStartup` is true (see `appsettings.*`).
- The codebase targets `net10.0` and depends on `Microsoft.SemanticKernel.Connectors.SqliteVec`, `Microsoft.Data.Sqlite`, and `CsvHelper`.

## Data & Embeddings
- SQLite schema lives in `DatabaseInitializer`: table `documents` plus `doc_embeddings` virtual table (rowids align with `documents.id`).
- `SqliteConnectionFactory` resolves the database path relative to the content root and hunts for `sqlite-vec`/`vec0` under `bin/.../runtimes/<rid>/native` or alongside the DB.
- If embeddings fail or vectors cannot be inserted, ingestion logs warnings and skips the row; dimension mismatches throw.
- CSV ingestion pulls from `Docs/` using `CsvHelper`, respecting include/exclude filters, `MaxFiles`, and `MaxRowsPerFile` (`appsettings.json`).

## Query Path
- `QueryService.QueryAsync` embeds the question via Ollama, queries `vec_distance_cosine` across `doc_embeddings`, and formats `ContextDocument` matches (score ascending = better).
- When no context is found or Ollama chat fails, the service returns a safe fallback string while still surfacing context snippets.
- Keep vector dimensions in sync with `Sqlite:EmbeddingDimensions`; misalignment raises an exception before querying.

## MCP Adapter
- `McpHandler` mirrors HTTP capabilities for Model Context Protocol clients: `list_tools`, `call_tool` (delegates to `QueryService`), `list_resources`, and `read_resource`.
- Resource URIs use the doc:// scheme with an optional chunk suffix after a hash; omit that suffix to stream the first 20 rows.
- `SqliteConnectionFactory.CreateConnection(loadExtensions: false)` is used for metadata-only reads to avoid extension requirements.

## Configuration
- `appsettings.json` captures defaults; `appsettings.Development.json` swaps the DB path to `data/food.dev.db`, halves `MaxRowsPerFile`, and forces rebuilds.
- Ollama settings define `Endpoint`, `EmbeddingModel` (`all-minilm`), `ChatModel` (`llama3`), and request timeout. Models must be pulled locally via `ollama pull ...`.
- Adjust ingestion scope through `Ingestion.IncludeFiles/ExcludeFiles`; at least one CSV must remain after filtering or `DocumentIngestor` throws.

## Developer Workflow
- Run locally with `dotnet run --project Simplz.Food.AI.csproj`; first boot performs ingestion and embedding.
- Trigger re-ingestion via `POST /ingest?force=true` or by deleting the DB under `data/` and restarting.
- Explore sample requests using `Simplz.Food.AI.http` (VS Code REST client or `curl`).
- Ensure the Ollama daemon is live before starting; embedding endpoints are synchronous and will block ingestion on failure.

## Conventions & Tips
- Services are singletons—avoid storing per-request state; prefer local variables.
- CSV rows are rendered by `DocumentIngestor.RenderRow` as `header: value` blocks; keep this shape if you tweak ingestion so prompts remain readable.
- Handle `SqliteException` gracefully when touching vector features to keep the app usable without sqlite-vec (see existing try/catch patterns).
- Logging favors informational messages around ingestion and vector loading; reuse these categories to keep diagnostics consistent.
