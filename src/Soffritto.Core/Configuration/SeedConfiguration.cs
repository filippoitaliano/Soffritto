using System.Text.Json.Serialization;

namespace Soffritto.Core.Configuration;

/// <summary>The seed's persistence system: decides which provider restores and saves it.</summary>
public enum SeedKind
{
    SqlServer,
    PostgreSql,
}

/// <summary>
/// A repository's database seed: the database engine of the Docker environments and the backup they
/// start from. Only the section of the chosen kind is written to the file.
/// </summary>
public sealed class SeedConfiguration
{
    private PostgreSqlSeedConfiguration? postgreSql;

    public SeedKind Kind { get; set; } = SeedKind.SqlServer;

    /// <summary>
    /// The seed file: .bak (or .7z with a single .bak) for SQL Server, a pg_dump file (.dump, custom
    /// format, or .sql, plain) for PostgreSQL. Empty = the slot database starts empty and the
    /// migrations build it.
    /// </summary>
    public string Path { get; set; } = string.Empty;

    [JsonIgnore]
    public SqlServerSeedConfiguration SqlServer { get; set; } = new();

    // Written only for SQL Server: a PostgreSQL seed does not carry an unused SQL Server section.
    [JsonPropertyName("sqlServer")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SqlServerSeedConfiguration? SqlServerSection
    {
        get => Kind == SeedKind.SqlServer ? SqlServer : null;
        set => SqlServer = value ?? new();
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PostgreSqlSeedConfiguration? PostgreSql
    {
        get => Kind == SeedKind.PostgreSql ? postgreSql ??= new() : postgreSql;
        set => postgreSql = value;
    }

    /// <summary>The slot database as every engine sees it: image, service, database, user, password, port.</summary>
    [JsonIgnore]
    public SlotDatabase Database => Kind switch
    {
        SeedKind.PostgreSql => new SlotDatabase(
            DatabaseProvider.PostgreSql,
            PostgreSql!.Image,
            PostgreSql.Service,
            PostgreSql.DatabaseName,
            PostgreSql.User,
            PostgreSql.Password,
            PostgreSqlSeedConfiguration.Port,
            0),
        _ => new SlotDatabase(
            DatabaseProvider.SqlServer,
            SqlServer.Image,
            SqlServer.Service,
            SqlServer.DatabaseName,
            "sa",
            SqlServer.Password,
            SqlServerSeedConfiguration.Port,
            SqlServer.MemoryLimitMb),
    };

    /// <summary>The seed file extensions of every kind (the setup's browse dialog).</summary>
    public static readonly IReadOnlyList<string> Extensions = [".bak", ".7z", ".dump", ".sql"];

    /// <summary>The seed file extensions of a kind.</summary>
    public static IReadOnlyList<string> ExtensionsOf(SeedKind kind) => kind switch
    {
        SeedKind.PostgreSql => [".dump", ".sql"],
        _ => [".bak", ".7z"],
    };
}

/// <summary>The containers' SQL Server: the slots' one and the temporary seed one.</summary>
public sealed class SqlServerSeedConfiguration
{
    public const string DefaultImage = "mcr.microsoft.com/mssql/server:2022-latest";

    public const int Port = 1433;

    /// <summary>The suggested password: it only protects containers bound to 127.0.0.1 holding development data.</summary>
    public const string ProposedPassword = "Soffritto_Sql1";

    public string Image { get; set; } = DefaultImage;

    public string DatabaseName { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public int MemoryLimitMb { get; set; } = 2048;

    /// <summary>The database service in the backend's compose file.</summary>
    public string Service { get; set; } = "db";
}

/// <summary>The containers' PostgreSQL: the slots' one and the temporary seed one.</summary>
public sealed class PostgreSqlSeedConfiguration
{
    public const string DefaultImage = "postgres:16";

    public const int Port = 5432;

    public string Image { get; set; } = DefaultImage;

    public string DatabaseName { get; set; } = string.Empty;

    public string User { get; set; } = "postgres";

    public string Password { get; set; } = string.Empty;

    /// <summary>The database service in the backend's compose file.</summary>
    public string Service { get; set; } = "db";
}

/// <summary>A Docker environment's database, whatever the engine.</summary>
/// <param name="MemoryLimitMb">SQL Server only; 0 for the other engines.</param>
public sealed record SlotDatabase(
    DatabaseProvider Provider,
    string Image,
    string Service,
    string DatabaseName,
    string User,
    string Password,
    int ContainerPort,
    int MemoryLimitMb)
{
    public string EngineName => Provider == DatabaseProvider.PostgreSql ? "PostgreSQL" : "SQL Server";

    /// <summary>The connection string to the database at host and port, in the engine's syntax.</summary>
    public string Connection(string host, int port) => Provider == DatabaseProvider.PostgreSql
        ? $"Host={host};Port={port};Database={DatabaseName};Username={User};Password={Password}"
        : $"Server={host},{port};Database={DatabaseName};User ID=sa;Password={Password};TrustServerCertificate=True";

    /// <summary>The server as the messages name it: 127.0.0.1,14011 for SQL Server, 127.0.0.1:14011 for PostgreSQL.</summary>
    public string Display(string host, int port) => Provider == DatabaseProvider.PostgreSql ? $"{host}:{port}" : $"{host},{port}";
}
