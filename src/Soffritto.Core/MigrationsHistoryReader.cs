using Microsoft.Data.SqlClient;

namespace Soffritto.Core;

public sealed record AppliedMigration(string MigrationId, string? ProductVersion);

/// <param name="Connected">The database responded: when the history table is missing there is an error, but the empty history is real.</param>
public sealed record HistoryReadResult(
    IReadOnlyList<AppliedMigration> Applied,
    string? Server,
    string? Database,
    string? Error,
    bool Connected = false);

/// <summary>The database a backend's connection string points to: decides the client that reads the migration history.</summary>
public enum DatabaseProvider
{
    SqlServer,
    PostgreSql,
}

public static class MigrationsHistoryReader
{
    private const string HistoryTable = "__EFMigrationsHistory";

    /// <summary>
    /// The provider from the keys of the connection string, with no setting to write: Host,
    /// Username and Port exist only in PostgreSQL's (SQL Server writes the port in Server,
    /// "host,port"); every other string stays SQL Server, as it always has.
    /// </summary>
    public static DatabaseProvider ProviderOf(string connectionString)
    {
        try
        {
            var keys = new System.Data.Common.DbConnectionStringBuilder { ConnectionString = connectionString }.Keys
                .Cast<string>()
                .Select(k => k.Replace(" ", string.Empty, StringComparison.Ordinal));
            return keys.Any(k => k.Equals("Host", StringComparison.OrdinalIgnoreCase)
                    || k.Equals("Username", StringComparison.OrdinalIgnoreCase)
                    || k.Equals("Port", StringComparison.OrdinalIgnoreCase))
                ? DatabaseProvider.PostgreSql
                : DatabaseProvider.SqlServer;
        }
        catch (ArgumentException)
        {
            return DatabaseProvider.SqlServer;
        }
    }

    /// <summary>Server and database named by the connection string, without connecting; nulls if it cannot be read.</summary>
    public static (string? Server, string? Database) Describe(string connectionString)
    {
        try
        {
            if (ProviderOf(connectionString) == DatabaseProvider.PostgreSql)
            {
                var npgsql = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
                return ($"{npgsql.Host}:{npgsql.Port}", npgsql.Database);
            }

            var sql = new SqlConnectionStringBuilder(connectionString);
            return (sql.DataSource, sql.InitialCatalog);
        }
        catch (Exception)
        {
            return (null, null);
        }
    }

    public static Task<HistoryReadResult> ReadAsync(
        string connectionString,
        int connectTimeoutSeconds = 10,
        CancellationToken cancellationToken = default)
        => ProviderOf(connectionString) == DatabaseProvider.PostgreSql
            ? ReadPostgreSqlAsync(connectionString, connectTimeoutSeconds, cancellationToken)
            : ReadSqlServerAsync(connectionString, connectTimeoutSeconds, cancellationToken);

    // EF Core's Npgsql provider writes the table with quoted names: "__EFMigrationsHistory" ("MigrationId", "ProductVersion").
    private static async Task<HistoryReadResult> ReadPostgreSqlAsync(string connectionString, int connectTimeoutSeconds, CancellationToken cancellationToken)
    {
        Npgsql.NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new Npgsql.NpgsqlConnectionStringBuilder(connectionString)
            {
                Timeout = connectTimeoutSeconds,
                CommandTimeout = connectTimeoutSeconds,
                ApplicationName = "Soffritto",
                Pooling = false,
            };
        }
        catch (Exception ex)
        {
            return new HistoryReadResult([], null, null, $"Invalid connection string: {ex.Message}");
        }

        var server = $"{builder.Host}:{builder.Port}";
        var database = builder.Database;

        try
        {
            await using var connection = new Npgsql.NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            await using var existsCommand = connection.CreateCommand();
            existsCommand.CommandText = "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_name = @table AND table_schema = ANY (current_schemas(false)))";
            existsCommand.Parameters.AddWithValue("table", HistoryTable);
            if (await existsCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                return new HistoryReadResult(
                    [],
                    server,
                    database,
                    $"Table {HistoryTable} is missing: no migration has ever been applied to this database.",
                    Connected: true);
            }

            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT \"MigrationId\", \"ProductVersion\" FROM \"{HistoryTable}\" ORDER BY \"MigrationId\"";

            var applied = new List<AppliedMigration>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                applied.Add(new AppliedMigration(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1)));
            }

            return new HistoryReadResult(applied, server, database, null, Connected: true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new HistoryReadResult([], server, database, ex.Message);
        }
    }

    private static async Task<HistoryReadResult> ReadSqlServerAsync(string connectionString, int connectTimeoutSeconds, CancellationToken cancellationToken)
    {
        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString)
            {
                ConnectTimeout = connectTimeoutSeconds,
                ApplicationName = "Soffritto",
            };
        }
        catch (Exception ex)
        {
            return new HistoryReadResult([], null, null, $"Invalid connection string: {ex.Message}");
        }

        var server = builder.DataSource;
        var database = builder.InitialCatalog;

        try
        {
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            await using var existsCommand = connection.CreateCommand();
            existsCommand.CommandText = "SELECT OBJECT_ID(@table, 'U')";
            existsCommand.CommandTimeout = connectTimeoutSeconds;
            existsCommand.Parameters.AddWithValue("@table", HistoryTable);

            var objectId = await existsCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (objectId is null or DBNull)
            {
                return new HistoryReadResult(
                    [],
                    server,
                    database,
                    $"Table {HistoryTable} is missing: no migration has ever been applied to this database.",
                    Connected: true);
            }

            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT [MigrationId], [ProductVersion] FROM [{HistoryTable}] ORDER BY [MigrationId]";
            command.CommandTimeout = connectTimeoutSeconds;

            var applied = new List<AppliedMigration>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                applied.Add(new AppliedMigration(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1)));
            }

            return new HistoryReadResult(applied, server, database, null, Connected: true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new HistoryReadResult([], server, database, ex.Message);
        }
    }
}
