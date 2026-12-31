using Soffritto.Core.Configuration;

namespace Soffritto.Core.Docker;

/// <summary>
/// Everything derived from a Docker environment N: compose project, slot folder,
/// ports, connections to its database (SQL Server or PostgreSQL), repositories in containers and worktrees.
/// </summary>
public sealed class DockerSlot
{
    public const int SqlServerPort = SqlServerSeedConfiguration.Port;

    public const string SlotEnvFile = "slot.env";

    public const string OverrideFile = "soffritto.override.yaml";

    /// <summary>In the slot folder when the web service declares no Compose Watch (written with the override).</summary>
    public const string NoWatchFile = "no-watch";

    private DockerSlot()
    {
    }

    /// <summary>N; 0 for the temporary seed container.</summary>
    public int Number { get; private init; }

    public bool IsSeed { get; private init; }

    public string Project { get; private init; } = string.Empty;

    /// <summary>The folder of slot.env, override and env_file: also the working folder of compose commands.</summary>
    public string ComposeFolder { get; private init; } = string.Empty;

    public string SlotEnvPath => Path.Combine(ComposeFolder, SlotEnvFile);

    public string OverridePath => Path.Combine(ComposeFolder, OverrideFile);

    public int DatabasePort { get; private init; }

    /// <summary>The database engine, image, user and container port.</summary>
    public SlotDatabase Database { get; private init; } = new SeedConfiguration().Database;

    /// <summary>The slot database's server as the guards' messages name it (127.0.0.1,N or 127.0.0.1:N).</summary>
    public string DatabaseDisplay => Database.Display("127.0.0.1", DatabasePort);

    public string DatabaseService { get; private init; } = "db";

    public string DatabaseName { get; private init; } = string.Empty;

    public string HostConnectionString { get; private init; } = string.Empty;

    /// <summary>The connection as seen from containers: the database service on the project's network.</summary>
    public string ContainerConnectionString { get; private init; } = string.Empty;

    /// <summary>The repository whose compose file the slot runs: the primary backend, or another one that names a compose file.</summary>
    public EnvironmentRepository? ComposeOwner { get; private init; }

    /// <summary>The repositories in a container: primary backend and frontend, generic repositories with a compose service.</summary>
    public IReadOnlyList<EnvironmentRepository> Containerized { get; private init; } = [];

    /// <summary>
    /// The database is Soffritto's (seed, guards, migrations): only with the primary backend. Without it
    /// the database, if any, is a plain service of the compose file.
    /// </summary>
    public bool HasDatabase { get; private init; }

    /// <summary>The compose service of a repository in a container; null if it stays out of the containers.</summary>
    public string? ServiceOf(EnvironmentRepository repository)
        => Containerized.Any(r => SameId(r, repository)) ? repository.Repository.DockerService : null;

    /// <summary>The primary backend, in the api container; null if the environment does not include it.</summary>
    public EnvironmentRepository? Backend { get; private init; }

    /// <summary>The primary frontend, in the web container; null if the environment does not include it.</summary>
    public EnvironmentRepository? Frontend { get; private init; }

    /// <summary>The slot's host ports (database and published services).</summary>
    public IReadOnlyList<SlotPort> Ports { get; private init; } = [];

    /// <summary>The environment's repositories with their worktree folders.</summary>
    public IReadOnlyList<EnvironmentRepository> Repositories { get; private init; } = [];

    public string? BackendWorktree => Backend?.Path;

    public string? FrontendWorktree => Frontend?.Path;

    public bool HasContainerizedFrontend => Frontend is not null;

    /// <summary>The containerized web has a Compose Watch: false when the compose file declares none for it.</summary>
    public bool HasWebWatch => Frontend is not null && !File.Exists(Path.Combine(ComposeFolder, NoWatchFile));

    public string? ApiService => Backend?.Repository.DockerService;

    public string? WebService => Frontend?.Repository.DockerService;

    /// <summary>The repository's first published port: host and container; null if it is not in a container.</summary>
    public (int Host, int Container)? PortOf(EnvironmentRepository repository)
    {
        if (!Containerized.Any(r => SameId(repository, r)))
        {
            return null;
        }

        return repository.Repository.DockerPublishedPorts.Select(p => PortMapping.TryParse(p, out var m) && m.Service is null ? m : (PortMapping?)null).FirstOrDefault(m => m is not null) is { } mapping
            ? (mapping.HostPort(Number), mapping.Container)
            : null;
    }

    /// <summary>
    /// The slot's services with a host port, as status and readiness show them: the database of
    /// Soffritto's, the api, the web, the other repositories in a container (HTTP), then the other
    /// published services of the compose file (TCP: a database without seed, a broker).
    /// </summary>
    public IEnumerable<SlotService> Services()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (HasDatabase && names.Add(DatabaseService))
        {
            yield return new SlotService(DatabaseService, DatabasePort, SlotServiceKind.Database);
        }

        foreach (var entry in new[] { Backend, Frontend }.OfType<EnvironmentRepository>().Concat(Containerized))
        {
            if (ServiceOf(entry) is { } service && PortOf(entry) is { } port && names.Add(service))
            {
                yield return new SlotService(service, port.Host, SlotServiceKind.Http);
            }
        }

        foreach (var port in Ports)
        {
            if (names.Add(port.Service))
            {
                yield return new SlotService(port.Service, port.Host, SlotServiceKind.Tcp);
            }
        }
    }

    /// <summary>The api URL from the host (http://127.0.0.1:&lt;port&gt;): 127.0.0.1 because the slot's ports are bound there.</summary>
    public string? ApiHostUrl => Backend is { } backend && PortOf(backend) is { } port ? $"http://127.0.0.1:{port.Host}" : null;

    /// <summary>The api URL from the other containers: the service on the project's network.</summary>
    public string? ApiContainerUrl => Backend is { } backend && PortOf(backend) is { } port ? $"http://{backend.Repository.DockerService}:{port.Container}" : null;

    /// <summary>A Docker environment's slot; <paramref name="composeFolder"/> replaces &lt;data folder&gt;\docker\ambiente-N (tests).</summary>
    public static DockerSlot Of(AppConfiguration c, EnvironmentDefinition environment, string? composeFolder = null)
    {
        var database = c.SlotDatabase(environment);
        var port = c.Docker.DatabasePortBase + environment.Number;
        var containerized = c.ContainerizedOf(environment);
        return new DockerSlot
        {
            Number = environment.Number,
            Project = DockerNames.Project(environment.Number),
            ComposeFolder = composeFolder ?? Path.Combine(ConfigurationFiles.DataFolder, "docker", $"ambiente-{environment.Number}"),
            DatabasePort = port,
            Database = database,
            DatabaseService = database.Service,
            DatabaseName = database.DatabaseName,
            HostConnectionString = database.Connection("127.0.0.1", port),
            ContainerConnectionString = database.Connection(database.Service, database.ContainerPort),
            Backend = containerized.FirstOrDefault(r => r.Type == RepositoryType.Backend),
            Frontend = containerized.FirstOrDefault(r => r.Type == RepositoryType.Frontend),
            ComposeOwner = c.ComposeOwnerOf(environment),
            Containerized = containerized,
            HasDatabase = c.HasManagedDatabase(environment),
            Ports = c.PortsOf(environment),
            Repositories = c.RepositoriesOf(environment),
        };
    }

    /// <summary>
    /// The temporary seed container: port databasePortBase, backend worktree with {n} =
    /// "seed" (e.g. backend-seed), no api container.
    /// </summary>
    public static DockerSlot Seed(AppConfiguration c, BackendConfiguration backend)
    {
        var database = (backend.Seed ?? new SeedConfiguration()).Database;
        var port = c.Docker.DatabasePortBase;
        var environment = new EnvironmentDefinition { Number = 0, Kind = EnvironmentKind.Docker, Repositories = [backend.Id], Root = c.DockerWorktreeRoot };
        var clone = Path.Combine(c.DockerWorktreeRoot, AppConfiguration.WorktreeFolder(c.CloneEntryOf(backend).Folder, "seed"));
        var worktree = new EnvironmentRepository(backend, environment, backend.PartPath is { } part ? Path.Combine(clone, part) : clone, IsPrimary: true) { ClonePath = clone };
        return new DockerSlot
        {
            Number = 0,
            IsSeed = true,
            Project = DockerNames.SeedContainer,
            ComposeFolder = Path.Combine(ConfigurationFiles.DataFolder, "docker", "seed"),
            DatabasePort = port,
            Database = database,
            DatabaseService = database.Service,
            DatabaseName = database.DatabaseName,
            HostConnectionString = database.Connection("127.0.0.1", port),
            ContainerConnectionString = database.Connection(database.Service, database.ContainerPort),
            Backend = worktree,
            ComposeOwner = worktree,
            Containerized = [worktree],
            HasDatabase = true,
            Ports = [new SlotPort(database.Service, port, database.ContainerPort)],
            Repositories = [worktree],
        };
    }

    private static bool SameId(EnvironmentRepository repository, EnvironmentRepository? other)
        => other is not null && string.Equals(repository.Id, other.Id, StringComparison.OrdinalIgnoreCase);
}

public enum SlotServiceKind
{
    /// <summary>The database of Soffritto's: seed, guards, migrations.</summary>
    Database,

    /// <summary>A repository in a container: ready when its port answers HTTP.</summary>
    Http,

    /// <summary>Another published service of the compose file: ready when its port accepts connections.</summary>
    Tcp,
}

/// <summary>A slot service with its host port.</summary>
public sealed record SlotService(string Name, int Port, SlotServiceKind Kind)
{
    public bool IsDatabase => Kind == SlotServiceKind.Database;
}
