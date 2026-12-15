using Npgsql;
using Soffritto.Core.Configuration;

namespace Soffritto.Core.Docker.Seed;

/// <summary>
/// The seed on PostgreSQL in a container: database created over Npgsql from the host, pg_restore
/// (custom-format .dump) or psql (plain .sql) and pg_dump run inside the container with docker exec,
/// files moved with docker cp. The password reaches the container tools through PGPASSWORD, never
/// on a command line.
/// </summary>
public sealed class PostgreSqlSeedProvider : ISeedProvider
{
    private const int CommandTimeoutSeconds = 3600;

    private const string SeedInContainer = "/tmp/soffritto-seed";

    private const string BackupInContainer = "/tmp/soffritto-out.dump";

    public SeedKind Kind => SeedKind.PostgreSql;

    public async Task<string?> StartTemporaryAsync(AppConfiguration c, Action<string>? log = null, CancellationToken ct = default)
    {
        if (c.PrimarySeed()?.Seed is not { Kind: SeedKind.PostgreSql } seed)
        {
            return "no backend has a PostgreSQL seed configured";
        }

        var pg = seed.PostgreSql!;
        var name = DockerNames.SeedContainer;
        if (await SqlServerSeedProvider.RemoveIfOursAsync(name, log, ct).ConfigureAwait(false) is { } error)
        {
            return error;
        }

        var port = c.Docker.DatabasePortBase;
        var run = await DockerCli.RunAsync(
            $"run --rm -d --name {name} --label {DockerNames.Label} -p 127.0.0.1:{port}:{PostgreSqlSeedConfiguration.Port} "
            + $"-e POSTGRES_USER={pg.User} -e POSTGRES_PASSWORD -e POSTGRES_DB={pg.DatabaseName} {pg.Image}",
            timeoutSeconds: 900,
            environment: new Dictionary<string, string> { ["POSTGRES_PASSWORD"] = pg.Password },
            ct: ct).ConfigureAwait(false);
        if (!run.Success)
        {
            return $"temporary seed container not started: {run.Tail(2)}";
        }

        log?.Invoke($"temporary container {name} started on 127.0.0.1:{port}");
        return null;
    }

    public Task<string?> StopTemporaryAsync(Action<string>? log = null, CancellationToken ct = default)
        => SqlServerSeedProvider.RemoveIfOursAsync(DockerNames.SeedContainer, log, ct);

    public async Task<string?> WaitReadyAsync(string hostConnectionString, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        // The maintenance database: the slot's one may not exist yet. The image's init phase listens
        // only on its socket, so a TCP answer means the final server is up.
        var connection = Maintenance(hostConnectionString, timeoutSeconds: 5);
        var limit = timeout ?? TimeSpan.FromSeconds(120);
        var started = DateTime.UtcNow;
        var last = "no response";
        while (true)
        {
            try
            {
                await using var open = new NpgsqlConnection(connection);
                await open.OpenAsync(ct).ConfigureAwait(false);
                await using var command = open.CreateCommand();
                command.CommandText = "SELECT 1";
                command.CommandTimeout = 5;
                if (await command.ExecuteScalarAsync(ct).ConfigureAwait(false) is 1)
                {
                    return null;
                }
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or IOException)
            {
                last = ex.Message;
            }

            if (DateTime.UtcNow - started > limit)
            {
                return $"PostgreSQL not ready within {limit.TotalSeconds:0} s: {last}";
            }

            await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
        }
    }

    public async Task<string?> CreateEmptyAsync(string container, string hostConnectionString, string database, Action<string>? log = null, CancellationToken ct = default)
    {
        if (await GuardAsync(container, hostConnectionString, database, ct).ConfigureAwait(false) is { } guard)
        {
            return guard;
        }

        try
        {
            log?.Invoke(await CreateIfMissingAsync(hostConnectionString, database, ct).ConfigureAwait(false)
                ? $"no seed file: database {database} created empty"
                : $"no seed file: database {database} already exists, kept as it is");
            return null;
        }
        catch (NpgsqlException ex)
        {
            return $"CREATE DATABASE failed: {ex.Message}";
        }
    }

    public async Task<string?> RestoreAsync(string container, string bakFile, string hostConnectionString, string database, Action<string>? log = null, CancellationToken ct = default)
    {
        if (await GuardAsync(container, hostConnectionString, database, ct).ConfigureAwait(false) is { } guard)
        {
            return guard;
        }

        var plain = Path.GetExtension(bakFile).Equals(".sql", StringComparison.OrdinalIgnoreCase);
        var copy = await DockerCli.CopyToAsync(container, bakFile, SeedInContainer, ct).ConfigureAwait(false);
        if (!copy.Success)
        {
            return $"docker cp of the seed failed: {copy.Tail(2)}";
        }

        try
        {
            // The seed replaces the database: a fresh one, so nothing of an earlier restore is left.
            await RecreateAsync(hostConnectionString, database, ct).ConfigureAwait(false);
            var user = new NpgsqlConnectionStringBuilder(hostConnectionString).Username ?? "postgres";
            var tool = plain
                ? $"psql -v ON_ERROR_STOP=1 -q -U {user} -d {database} -f {SeedInContainer}"
                : $"pg_restore --no-owner --no-privileges -U {user} -d {database} {SeedInContainer}";
            var restore = await ExecAsync(container, tool, hostConnectionString, ct).ConfigureAwait(false);
            if (!restore.Success)
            {
                return $"{(plain ? "psql" : "pg_restore")} failed: {restore.Tail(3)}";
            }

            log?.Invoke($"database {database} restored from {Path.GetFileName(bakFile)} ({new FileInfo(bakFile).Length} bytes)");
            return null;
        }
        catch (NpgsqlException ex)
        {
            return $"restore failed: {ex.Message}";
        }
        finally
        {
            await DockerCli.ExecAsync(container, $"rm -f {SeedInContainer}", user: "0", ct: CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// pg_dump in custom format to <paramref name="targetFile"/>, which must not exist: only on the
    /// temporary seed container, like the SQL Server backup. Error or null.
    /// </summary>
    public async Task<string?> BackupAsync(string container, string hostConnectionString, string database, string targetFile, Action<string>? log = null, CancellationToken ct = default)
    {
        if (!string.Equals(container, DockerNames.SeedContainer, StringComparison.Ordinal))
        {
            return $"the backup runs only on the temporary seed container ({DockerNames.SeedContainer}), not on {container}";
        }

        if (await GuardAsync(container, hostConnectionString, database, ct).ConfigureAwait(false) is { } guard)
        {
            return guard;
        }

        if (File.Exists(targetFile))
        {
            return $"{targetFile} already exists: the backup does not overwrite it";
        }

        var temporary = targetFile + ".tmp";
        var done = false;
        try
        {
            var user = new NpgsqlConnectionStringBuilder(hostConnectionString).Username ?? "postgres";
            var dump = await ExecAsync(container, $"pg_dump -Fc --no-owner -U {user} -d {database} -f {BackupInContainer}", hostConnectionString, ct).ConfigureAwait(false);
            if (!dump.Success)
            {
                return $"pg_dump failed: {dump.Tail(3)}";
            }

            var copy = await DockerCli.CopyFromAsync(container, BackupInContainer, temporary, ct).ConfigureAwait(false);
            if (!copy.Success)
            {
                return $"docker cp of the backup failed: {copy.Tail(2)}";
            }

            File.Move(temporary, targetFile, overwrite: false);
            done = true;
            log?.Invoke($"backup written to {targetFile} ({new FileInfo(targetFile).Length} bytes)");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"backup not written to {targetFile}: {ex.Message}";
        }
        finally
        {
            await DockerCli.ExecAsync(container, $"rm -f {BackupInContainer}", user: "0", ct: CancellationToken.None).ConfigureAwait(false);
            if (!done)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    public Task<HistoryReadResult> ReadAppliedMigrationsAsync(string hostConnectionString, CancellationToken ct = default)
        => MigrationsHistoryReader.ReadAsync(new NpgsqlConnectionStringBuilder(hostConnectionString) { Pooling = false }.ConnectionString, cancellationToken: ct);

    // The connection must point to the port the container publishes on the host and to the expected
    // database: this way the restore and the dump never go to another server.
    private static async Task<string?> GuardAsync(string container, string hostConnectionString, string database, CancellationToken ct)
    {
        var port = await DockerCli.RunAsync($"port {container} {PostgreSqlSeedConfiguration.Port}/tcp", timeoutSeconds: 15, ct: ct).ConfigureAwait(false);
        var published = port.Success
            ? port.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.StartsWith("127.0.0.1:", StringComparison.Ordinal))
                .Select(l => int.TryParse(l["127.0.0.1:".Length..], out var p) ? p : (int?)null)
                .FirstOrDefault(p => p is not null)
            : null;
        if (published is not { } hostPort)
        {
            return $"container {container} does not publish PostgreSQL on 127.0.0.1: operation stopped";
        }

        return DatabaseGuard.CheckConnectionString(hostConnectionString, hostPort, database);
    }

    private static Task<ProcessOutcome> ExecAsync(string container, string command, string hostConnectionString, CancellationToken ct)
        => DockerCli.RunAsync(
            $"exec -e PGPASSWORD {container} {command}",
            timeoutSeconds: CommandTimeoutSeconds,
            environment: new Dictionary<string, string> { ["PGPASSWORD"] = new NpgsqlConnectionStringBuilder(hostConnectionString).Password ?? string.Empty },
            ct: ct);

    private static async Task<bool> CreateIfMissingAsync(string hostConnectionString, string database, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(Maintenance(hostConnectionString));
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var exists = connection.CreateCommand();
        exists.CommandText = "SELECT 1 FROM pg_database WHERE datname = @name";
        exists.Parameters.AddWithValue("name", database);
        if (await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is 1)
        {
            return false;
        }

        await using var create = connection.CreateCommand();
        create.CommandText = $"CREATE DATABASE {Name(database)}";
        create.CommandTimeout = CommandTimeoutSeconds;
        await create.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return true;
    }

    private static async Task RecreateAsync(string hostConnectionString, string database, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(Maintenance(hostConnectionString));
        await connection.OpenAsync(ct).ConfigureAwait(false);
        foreach (var sql in new[] { $"DROP DATABASE IF EXISTS {Name(database)} WITH (FORCE)", $"CREATE DATABASE {Name(database)}" })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandTimeout = CommandTimeoutSeconds;
            await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    // Pooling = false on all of the provider's connections: the temporary container is recreated
    // on the same port, and a pooled connection to the removed one would fail.
    private static string Maintenance(string connectionString, int timeoutSeconds = 15)
        => new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false, Timeout = timeoutSeconds }.ConnectionString;

    private static string Name(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}
