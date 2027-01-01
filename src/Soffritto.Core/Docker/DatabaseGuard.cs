using Microsoft.Data.SqlClient;
using Npgsql;

namespace Soffritto.Core.Docker;

/// <summary>Where a connection string points: host, port (null when it names none) and database, in either engine's syntax.</summary>
public sealed record ConnectionTarget(DatabaseProvider Provider, string Host, int? Port, string Database, string Server)
{
    /// <summary>The target, or null if the string cannot be read.</summary>
    public static ConnectionTarget? Parse(string connectionString)
    {
        try
        {
            if (MigrationsHistoryReader.ProviderOf(connectionString) == DatabaseProvider.PostgreSql)
            {
                var pg = new NpgsqlConnectionStringBuilder(connectionString);
                var host = (pg.Host ?? string.Empty).Trim();
                return new ConnectionTarget(DatabaseProvider.PostgreSql, host, pg.Port, pg.Database ?? string.Empty, $"{host}:{pg.Port}");
            }

            var sql = new SqlConnectionStringBuilder(connectionString);
            var server = Normalize(sql.DataSource);
            var comma = server.LastIndexOf(',');
            return comma > 0 && int.TryParse(server[(comma + 1)..], out var sqlPort)
                ? new ConnectionTarget(DatabaseProvider.SqlServer, server[..comma], sqlPort, sql.InitialCatalog, sql.DataSource)
                : new ConnectionTarget(DatabaseProvider.SqlServer, server, null, sql.InitialCatalog, sql.DataSource);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException or InvalidCastException)
        {
            return null;
        }
    }

    private static string Normalize(string dataSource)
    {
        var server = dataSource.Replace(" ", string.Empty);
        return server.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase) ? server[4..] : server;
    }
}

/// <summary>
/// The guards on a Docker environment's database: before reading migrations, updating,
/// restoring or starting the api, the connection must point to its slot's database (SQL Server or
/// PostgreSQL). Messages state file, server and database, never the password.
/// </summary>
public static class DatabaseGuard
{
    private static readonly string[] LocalHosts = ["127.0.0.1", "localhost"];

    /// <summary>
    /// The connection the worktree uses (the first appsettings with the connection string, like
    /// <see cref="ConnectionStringLocator"/>) points to 127.0.0.1 at &lt;port&gt; and to the expected database. Error or null.
    /// </summary>
    public static string? Check(string root, ProbeOptions probe, int port, string database)
    {
        var (connection, file, error) = ConnectionStringLocator.Find(root, probe);
        if (connection is null)
        {
            return $"cannot verify the slot database in {root}: {error}";
        }

        return CheckConnectionString(connection, port, database, $"{file} in {root}");
    }

    /// <summary>
    /// The port of the database server on this machine (127.0.0.1 or localhost with an explicit port)
    /// that the clone's connection points to; null if it points elsewhere or cannot be read. This way a
    /// local environment can use the database in a Docker slot's container.
    /// </summary>
    public static int? LocalPortOf(string root, ProbeOptions probe)
        => ConnectionStringLocator.Find(root, probe).ConnectionString is { } connection
            && ConnectionTarget.Parse(connection) is { Port: { } port } target
            && LocalHosts.Contains(target.Host, StringComparer.OrdinalIgnoreCase)
                ? port
                : null;

    /// <summary>A connection from the host (e.g. to the temporary seed container) points to 127.0.0.1 at &lt;port&gt; and to the expected database.</summary>
    public static string? CheckConnectionString(string connectionString, int port, string database)
        => CheckConnectionString(connectionString, port, database, "the connection");

    /// <summary>
    /// The container's environment (name → value, as compose resolves it) has
    /// ConnectionStrings__&lt;name&gt; pointing to the slot's database service and to the expected
    /// database; <paramref name="containerPort"/> is the engine's port, accepted when written.
    /// </summary>
    public static string? CheckContainer(
        IReadOnlyDictionary<string, string> container,
        string connectionStringName,
        string dbService,
        string database,
        int containerPort = SqlServerSeedPort,
        string what = "the api container")
    {
        var name = $"ConnectionStrings__{connectionStringName}";
        var value = container.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
        if (string.IsNullOrWhiteSpace(value))
        {
            return $"{what} has no {name}: without it, it would use the connection from the image's files instead of the slot database";
        }

        var where = $"the container's {name}";
        if (ConnectionTarget.Parse(value) is not { } target)
        {
            return $"{where}: unreadable connection string";
        }

        var expected = target.Provider == DatabaseProvider.PostgreSql ? $"{dbService}:{containerPort}" : $"{dbService},{containerPort}";
        return string.Equals(target.Host, dbService, StringComparison.OrdinalIgnoreCase)
            && (target.Port is null || target.Port == containerPort)
            && string.Equals(target.Database, database, StringComparison.OrdinalIgnoreCase)
                ? null
                : Mismatch(where, target, expected, database);
    }

    private const int SqlServerSeedPort = Configuration.SqlServerSeedConfiguration.Port;

    private static string? CheckConnectionString(string connection, int port, string database, string where)
    {
        if (ConnectionTarget.Parse(connection) is not { } target)
        {
            return $"{where}: unreadable connection string";
        }

        var expected = target.Provider == DatabaseProvider.PostgreSql ? $"127.0.0.1:{port}" : $"127.0.0.1,{port}";
        return LocalHosts.Contains(target.Host, StringComparer.OrdinalIgnoreCase)
            && target.Port == port
            && string.Equals(target.Database, database, StringComparison.OrdinalIgnoreCase)
                ? null
                : Mismatch(where, target, expected, database);
    }

    private static string Mismatch(string where, ConnectionTarget target, string expectedServer, string database)
        => $"{where} points to {DisplayOrMissing(target.Server)} / {DisplayOrMissing(target.Database)}, not to the slot database {expectedServer} / {database}: operation stopped";

    private static string DisplayOrMissing(string value) => value.Length > 0 ? value : "(empty)";
}
