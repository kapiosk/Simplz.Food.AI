using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Simplz.Food.AI.Options;

namespace Simplz.Food.AI.Services;

public class SqliteConnectionFactory
{
    private readonly SqliteOptions _options;
    private readonly ILogger<SqliteConnectionFactory> _logger;
    private readonly string _connectionString;

    static SqliteConnectionFactory()
    {
        SQLitePCL.Batteries_V2.Init();
    }

    public SqliteConnectionFactory(IOptions<SqliteOptions> options, IHostEnvironment environment, ILogger<SqliteConnectionFactory> logger)
    {
        _options = options.Value;
        _logger = logger;
        var requestedPath = _options.DatabasePath;
        if (!Path.IsPathRooted(requestedPath))
        {
            requestedPath = Path.Combine(environment.ContentRootPath, requestedPath);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(requestedPath)!);
        _options.DatabasePath = requestedPath;

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = requestedPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        };

        _connectionString = builder.ConnectionString;
    }

    public SqliteConnection CreateConnection(bool loadExtensions = true)
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();

        if (loadExtensions)
        {
            TryLoadVecExtension(connection);
        }

        return connection;
    }

    private void TryLoadVecExtension(SqliteConnection connection)
    {
        try
        {
            connection.EnableExtensions();
            var extensionPath = ResolveExtensionPath();
            _logger.LogInformation("Attempting to load sqlite-vec extension from {Path}", extensionPath);
            connection.LoadExtension(extensionPath);
            _logger.LogInformation("Successfully loaded sqlite-vec extension from {Path}", extensionPath);

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT name FROM pragma_function_list WHERE name LIKE 'vec%';";
            using var reader = command.ExecuteReader();
            var functions = new List<string>();
            while (reader.Read())
            {
                functions.Add(reader.GetString(0));
            }

            _logger.LogInformation("sqlite-vec functions available: {Functions}", string.Join(", ", functions));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to load sqlite-vec extension. Vector search features are disabled.");
        }
    }

    private string ResolveExtensionPath()
    {
        if (!string.IsNullOrWhiteSpace(_options.SqliteVecPath))
        {
            return _options.SqliteVecPath;
        }

        var dbDirectory = Path.GetDirectoryName(_options.DatabasePath)!;
        foreach (var candidate in EnumerateCandidatePaths(dbDirectory))
        {
            if (candidate is "sqlite-vec" or "vec0" || File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "vec0";
    }

    private static IEnumerable<string> EnumerateCandidatePaths(string dbDirectory)
    {
        var runtimeId = GetRuntimeIdentifier();

        yield return Path.Combine(dbDirectory, "sqlite-vec.dll");
        yield return Path.Combine(dbDirectory, "vec0.dll");
        yield return Path.Combine(AppContext.BaseDirectory, "sqlite-vec.dll");
        yield return Path.Combine(AppContext.BaseDirectory, "vec0.dll");

        if (!string.IsNullOrEmpty(runtimeId))
        {
            yield return Path.Combine(AppContext.BaseDirectory, "runtimes", runtimeId, "native", "sqlite-vec.dll");
            yield return Path.Combine(AppContext.BaseDirectory, "runtimes", runtimeId, "native", "vec0.dll");
        }

        yield return "sqlite-vec";
        yield return "vec0";
    }

    private static string? GetRuntimeIdentifier()
    {
        var arch = RuntimeInformation.ProcessArchitecture;

        if (OperatingSystem.IsWindows())
        {
            return arch switch
            {
                Architecture.X64 => "win-x64",
                Architecture.X86 => "win-x86",
                Architecture.Arm64 => "win-arm64",
                Architecture.Arm => "win-arm",
                _ => null
            };
        }

        if (OperatingSystem.IsLinux())
        {
            return arch switch
            {
                Architecture.X64 => "linux-x64",
                Architecture.X86 => "linux-x86",
                Architecture.Arm64 => "linux-arm64",
                Architecture.Arm => "linux-arm",
                Architecture.S390x => "linux-s390x",
                Architecture.Ppc64le => "linux-ppc64le",
                _ => null
            };
        }

        if (OperatingSystem.IsMacOS())
        {
            return arch switch
            {
                Architecture.X64 => "osx-x64",
                Architecture.Arm64 => "osx-arm64",
                _ => null
            };
        }

        return null;
    }
}
