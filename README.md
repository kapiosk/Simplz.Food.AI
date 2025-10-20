# Simplz.Food.AI

This service ingests food-related CSV documents into SQLite, stores embeddings via `sqlite-vec`, and exposes both HTTP and Model Context Protocol (MCP) interfaces backed by Ollama for semantic querying.

## Prerequisites

- [.NET 8 or newer](https://dotnet.microsoft.com/)
- [Ollama](https://ollama.com/) running locally (default `http://localhost:11434`)
- Ollama models:
  - `ollama pull all-minilm`
  - `ollama pull llama3`
- `sqlite-vec` shared library reachable by the application (the bundled `vec0` binary from `Microsoft.SemanticKernel.Connectors.SqliteVec` is detected automatically; drop in a custom build only if you have one already).

## Configuration

Key settings live in `appsettings.json`:

- `Sqlite` controls where the database lives and the embedding dimensions (384 for `all-minilm`).
- `Ollama` specifies endpoint and models for embeddings plus chat generation.
- `Ingestion` chooses which CSV files from `Docs/` are imported and how many rows per file to embed.

Development overrides in `appsettings.Development.json` build a separate database and re-run ingestion on every launch.

## Running the service

```powershell
# from the repository root
dotnet run --project Simplz.Food.AI.csproj
```

On first launch the app:

1. Creates/initialises the SQLite database and loads `sqlite-vec`/`vec0`.
2. Imports the selected CSV files inside `Docs/` (default: `nutrient.csv`, `food.csv`, `measure_unit.csv`, `food_category.csv`).
3. Requests embeddings from Ollama and stores them in the `doc_embeddings` virtual table.

## HTTP endpoints

- `GET /healthz` – simple readiness probe.
- `POST /ingest?force=true` – re-run ingestion (set `force=false` to keep existing data).
- `POST /query` – semantic question answering.

Example query body:

```json
{
  "question": "Which nutrients are tracked for calcium?",
  "limit": 5
}
```

The response returns the LLM answer plus the matching context chunks sourced from SQLite.

## MCP endpoint

`POST /mcp` exposes a minimal JSON-RPC 2.0 MCP server with the following methods:

- `list_tools` – advertises the `query` tool.
- `call_tool` – accepts `{ "name": "query", "arguments": { "question": "...", "limit": 3 } }`.
- `list_resources` and `read_resource` – expose ingested CSV snippets.
- `ping` / `initialize` – basic protocol plumbing.

Typical MCP request:

```json
{
  "jsonrpc": "2.0",
  "id": 1,
  "method": "call_tool",
  "params": {
    "name": "query",
    "arguments": {
      "question": "List top nutrients for eggs.",
      "limit": 3
    }
  }
}
```

## Troubleshooting

- **`sqlite-vec` errors**: confirm the shared library is discoverable (matching architecture). The default binary shipped with `Microsoft.SemanticKernel.Connectors.SqliteVec` lives under `bin/<tfm>/runtimes/<rid>/native/vec0.dll`.
- **Embedding dimension mismatch**: ensure the configured embedding model matches `Sqlite:EmbeddingDimensions`.
- **Ollama failures**: verify the daemon is running and the models are available locally.
