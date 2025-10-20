using System.Globalization;
using System.Text;
using System.Linq;
using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Simplz.Food.AI.Models;
using Simplz.Food.AI.Options;

namespace Simplz.Food.AI.Services;

public class DocumentIngestor
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly OllamaClient _ollamaClient;
    private readonly ILogger<DocumentIngestor> _logger;
    private readonly IngestionOptions _ingestionOptions;
    private readonly SqliteOptions _sqliteOptions;
    private readonly string _docsRoot;

    public DocumentIngestor(
        SqliteConnectionFactory connectionFactory,
        OllamaClient ollamaClient,
        IOptions<IngestionOptions> ingestionOptions,
        IOptions<SqliteOptions> sqliteOptions,
        IHostEnvironment environment,
        ILogger<DocumentIngestor> logger)
    {
        _connectionFactory = connectionFactory;
        _ollamaClient = ollamaClient;
        _logger = logger;
        _ingestionOptions = ingestionOptions.Value;
        _sqliteOptions = sqliteOptions.Value;
        _docsRoot = ResolveDocsRoot(_ingestionOptions.DocsPath, environment.ContentRootPath);
    }

    public async Task<IngestResponse> EnsureIngestedAsync(bool forceRebuild, CancellationToken cancellationToken = default)
    {
        await using var connection = _connectionFactory.CreateConnection();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var existingChunks = await CountChunksAsync(connection, cancellationToken);
        if (!forceRebuild && existingChunks > 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return new IngestResponse(await CountDocumentsAsync(connection, cancellationToken), existingChunks, false);
        }

        await ClearExistingAsync(connection, cancellationToken);

        var filesToProcess = SelectFiles();
        var ingestResult = await IngestFilesAsync(connection, filesToProcess, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return ingestResult with { Rebuilt = true };
    }

    private IReadOnlyList<string> SelectFiles()
    {
        if (!Directory.Exists(_docsRoot))
        {
            throw new DirectoryNotFoundException($"Docs path '{_docsRoot}' was not found.");
        }

        var allCsvFiles = Directory.EnumerateFiles(_docsRoot, "*.csv", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .Cast<string>();

        var includeFilter = _ingestionOptions.IncludeFiles.Length > 0
            ? new HashSet<string>(_ingestionOptions.IncludeFiles, StringComparer.OrdinalIgnoreCase)
            : null;

        var excludeFilter = _ingestionOptions.ExcludeFiles.Length > 0
            ? new HashSet<string>(_ingestionOptions.ExcludeFiles, StringComparer.OrdinalIgnoreCase)
            : null;

        var selected = allCsvFiles
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Where(name => includeFilter is null || includeFilter.Contains(name))
            .Where(name => excludeFilter is null || !excludeFilter.Contains(name))
            .Take(_ingestionOptions.MaxFiles)
            .Select(name => Path.Combine(_docsRoot, name))
            .ToList();

        if (selected.Count == 0)
        {
            throw new InvalidOperationException("No CSV files selected for ingestion. Update IncludeFiles/ExcludeFiles options.");
        }

        return selected;
    }

    private static string ResolveDocsRoot(string requestedPath, string contentRoot)
    {
        if (Path.IsPathRooted(requestedPath))
        {
            return requestedPath;
        }

        return Path.Combine(contentRoot, requestedPath);
    }

    private static async Task<int> CountChunksAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM doc_embeddings";
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    private static async Task<int> CountDocumentsAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM documents";
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    private static async Task ClearExistingAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            await using var clearEmbeddings = connection.CreateCommand();
            clearEmbeddings.CommandText = "DELETE FROM doc_embeddings";
            await clearEmbeddings.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (SqliteException)
        {
            // The vector table does not exist yet; ignore.
        }

        await using var clearDocuments = connection.CreateCommand();
        clearDocuments.CommandText = "DELETE FROM documents";
        await clearDocuments.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<IngestResponse> IngestFilesAsync(SqliteConnection connection, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        var documents = 0;
        var chunks = 0;

        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            _logger.LogInformation("Ingesting {File}...", fileName);
            var chunksBefore = chunks;

            using var reader = new StreamReader(file);
            var config = new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                DetectDelimiter = true,
                TrimOptions = TrimOptions.Trim,
                BadDataFound = null
            };

            using var csv = new CsvReader(reader, config);
            if (!await csv.ReadAsync())
            {
                _logger.LogWarning("Skipped {File} because it contains no rows.", fileName);
                continue;
            }

            csv.ReadHeader();

            var rowIndex = 0;
            var chunkIndex = 0;
            while (await csv.ReadAsync() && rowIndex < _ingestionOptions.MaxRowsPerFile)
            {
                var content = RenderRow(csv);
                rowIndex++;

                if (string.IsNullOrWhiteSpace(content))
                {
                    continue;
                }

                float[]? embedding;
                try
                {
                    embedding = await _ollamaClient.CreateEmbeddingAsync(content, cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to embed row {Row} from {File}", rowIndex, fileName);
                    continue;
                }

                if (embedding is null || embedding.Length != _sqliteOptions.EmbeddingDimensions)
                {
                    _logger.LogWarning("Embedding dimension mismatch for row {Row} in {File}", rowIndex, fileName);
                    continue;
                }

                var docId = await InsertDocumentAsync(connection, fileName, chunkIndex, content, cancellationToken);
                await InsertEmbeddingAsync(connection, docId, embedding, cancellationToken);
                chunkIndex++;
                chunks++;
            }

            if (chunks > chunksBefore)
            {
                documents++;
            }
            else
            {
                _logger.LogWarning("No usable rows found in {File}; nothing was ingested.", fileName);
            }
        }

        return new IngestResponse(documents, chunks, false);
    }

    private static string RenderRow(CsvReader csv)
    {
        var builder = new StringBuilder();
        foreach (var header in csv.HeaderRecord ?? Array.Empty<string>())
        {
            var value = csv.GetField(header);
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            builder.Append(header).Append(':').Append(' ').AppendLine(value);
        }

        return builder.ToString().Trim();
    }

    private static async Task<long> InsertDocumentAsync(SqliteConnection connection, string source, int chunkIndex, string content, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO documents (source, chunk_index, content)
            VALUES ($source, $chunkIndex, $content);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$source", source);
        command.Parameters.AddWithValue("$chunkIndex", chunkIndex);
        command.Parameters.AddWithValue("$content", content);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private static async Task InsertEmbeddingAsync(SqliteConnection connection, long documentId, float[] embedding, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT INTO doc_embeddings (rowid, embedding)
                VALUES ($rowId, vec_f32($embedding));
                """;
            command.Parameters.AddWithValue("$rowId", documentId);
            command.Parameters.AddWithValue("$embedding", EmbeddingUtilities.ToJson(embedding));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (SqliteException ex)
        {
            throw new InvalidOperationException("Failed to insert vector data. Ensure the sqlite-vec extension is installed and configured.", ex);
        }
    }
}
