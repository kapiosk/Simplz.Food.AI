using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Simplz.Food.AI.Options;

namespace Simplz.Food.AI.Services;

public class DatabaseInitializer
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly SqliteOptions _sqliteOptions;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(SqliteConnectionFactory connectionFactory, IOptions<SqliteOptions> sqliteOptions, ILogger<DatabaseInitializer> logger)
    {
        _connectionFactory = connectionFactory;
        _sqliteOptions = sqliteOptions.Value;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = _connectionFactory.CreateConnection();

        await ExecuteNonQueryAsync(connection, "PRAGMA journal_mode = WAL;", cancellationToken);
        await ExecuteNonQueryAsync(connection, "PRAGMA synchronous = NORMAL;", cancellationToken);
        await ExecuteNonQueryAsync(connection, "PRAGMA foreign_keys = ON;", cancellationToken);
        await ExecuteNonQueryAsync(connection, "PRAGMA temp_store = MEMORY;", cancellationToken);
        await ExecuteNonQueryAsync(connection, "PRAGMA mmap_size = 134217728;", cancellationToken);

        await ExecuteNonQueryAsync(connection,
            """
            CREATE TABLE IF NOT EXISTS documents (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                source TEXT NOT NULL,
                chunk_index INTEGER NOT NULL,
                content TEXT NOT NULL,
                created_at TEXT NOT NULL DEFAULT (datetime('now'))
            );
            """, cancellationToken);

        await TryExecuteNonQueryAsync(connection, "DROP TABLE IF EXISTS doc_embeddings;", cancellationToken);

        var embeddingTableSql =
            $"""
            CREATE VIRTUAL TABLE IF NOT EXISTS doc_embeddings USING vec0(
                embedding FLOAT[{_sqliteOptions.EmbeddingDimensions}]
            );
            """;

        await TryExecuteNonQueryAsync(connection, embeddingTableSql, cancellationToken);

        _logger.LogInformation("Database ready at {Path}", _sqliteOptions.DatabasePath);
    }

    private static async Task ExecuteNonQueryAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task TryExecuteNonQueryAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        try
        {
            await ExecuteNonQueryAsync(connection, sql, cancellationToken);
        }
        catch (SqliteException ex)
        {
            _logger.LogWarning(ex, "Skipping optional SQL because the sqlite-vec extension is unavailable: {Sql}", sql);
        }
    }
}
