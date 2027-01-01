namespace Soffritto.Core.Configuration;

/// <summary>Settings shared by Docker environments: where worktrees are created and their database ports.</summary>
public sealed class DockerConfiguration
{
    /// <summary>The folder for the Docker environments' worktrees; empty = &lt;root&gt;\SoffrittoData\worktrees.</summary>
    public string WorktreeRoot { get; set; } = string.Empty;

    /// <summary>Base of the databases' host ports: slot N uses base + N, the seed container uses the base itself.</summary>
    public int DatabasePortBase { get; set; } = DockerDefaults.DatabasePortBase;

    /// <summary>
    /// The local environment Docker environments read secrets and local files from before 2.0.286; null = the
    /// first local one. Read only by <see cref="Env.PrivateFiles.AdoptAsync"/>, which copies them once.
    /// </summary>
    public int? TemplateEnvironment { get; set; }
}

/// <summary>A repository's service in a Docker environment; empty fields take the type's defaults (<see cref="DockerDefaults"/>).</summary>
public sealed class DockerServiceConfiguration
{
    /// <summary>
    /// Ports as "base:container port": slot N publishes base + N. "service=base:container port"
    /// publishes a port of another compose service (e.g. a database or a broker that is no catalog entry).
    /// </summary>
    public List<string> PublishedPorts { get; set; } = [];

    /// <summary>
    /// The slot's compose file, relative to the repository root (backend only). Several files are
    /// separated by ';' and merged in order, as with COMPOSE_FILE (e.g. docker-compose.yml;docker-compose.override.yml).
    /// </summary>
    public string Compose { get; set; } = string.Empty;

    /// <summary>The Dockerfile, relative to the repository root: it is also the path relative to the build context.</summary>
    public string Dockerfile { get; set; } = string.Empty;

    /// <summary>Absolute folder of a checkout with the Docker files, copied into the worktree when the branch lacks them.</summary>
    public string FilesFallback { get; set; } = string.Empty;

    /// <summary>The service name in the compose file.</summary>
    public string Service { get; set; } = string.Empty;

    /// <summary>
    /// Files git does not have and the repository needs, relative to its root: without them in
    /// <see cref="DockerDefaults.PrivateFilesFolder"/> there is a warning. What is in that folder is copied anyway.
    /// </summary>
    public List<string> LocalFiles { get; set; } = [];

    /// <summary>
    /// Backend only: the compose service that applies the migrations (a one-shot container that exits
    /// when done). Empty = Soffritto applies them with dotnet ef.
    /// </summary>
    public string? Migrator { get; set => field = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); }
}

/// <summary>A published port: slot N exposes it on the host at <see cref="Base"/> + N.</summary>
/// <param name="Service">The compose service that publishes it; null = the repository's own service.</param>
public readonly record struct PortMapping(int Base, int Container, string? Service = null)
{
    public int HostPort(int number) => Base + number;

    public override string ToString() => Service is null ? $"{Base}:{Container}" : $"{Service}={Base}:{Container}";

    public static bool TryParse(string? text, out PortMapping mapping)
    {
        mapping = default;
        var value = (text ?? string.Empty).Trim();
        string? service = null;
        var equals = value.IndexOf('=');
        if (equals >= 0)
        {
            service = value[..equals].Trim();
            value = value[(equals + 1)..];
            if (service.Length == 0 || !service.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_'))
            {
                return false;
            }
        }

        var parts = value.Split(':');
        if (parts.Length != 2
            || !int.TryParse(parts[0].Trim(), out var hostBase)
            || !int.TryParse(parts[1].Trim(), out var container)
            || hostBase is < 1 or > 65535 - AppConfiguration.MaxEnvironmentNumber
            || container is < 1 or > 65535)
        {
            return false;
        }

        mapping = new PortMapping(hostBase, container, service);
        return true;
    }
}

/// <summary>A host port of a Docker environment, with the compose service that publishes it.</summary>
public sealed record SlotPort(string Service, int Host, int Container);

/// <summary>The suggested values for Docker environments: used by empty configuration fields and by the setup's "Suggested values".</summary>
public static class DockerDefaults
{
    public const int DatabasePortBase = 14000;

    /// <summary>The folder under the root that holds what Soffritto creates there: worktrees, bare repositories, seeds, private files.</summary>
    public const string DataFolder = "SoffrittoData";

    public static string WorktreeRoot(string root) => Path.Combine(root, DataFolder, "worktrees");

    public static string BareRepository(string root, string repositoryName) => Path.Combine(root, DataFolder, "bare-repos", $"{repositoryName}.git");

    public static string SeedsFolder(string root) => Path.Combine(root, DataFolder, "seeds");

    /// <summary>The files git does not have, one folder per repository (<see cref="Env.PrivateFiles"/>).</summary>
    public static string PrivateFilesFolder(string root) => Path.Combine(root, DataFolder, "private-files");

    public static string Compose(RepositoryType type) => type == RepositoryType.Backend ? "compose.yaml" : string.Empty;

    public static string Dockerfile(RepositoryType type) => type is RepositoryType.Backend or RepositoryType.Frontend ? "Dockerfile" : string.Empty;

    public static string Service(RepositoryType type) => type switch
    {
        RepositoryType.Backend => "api",
        RepositoryType.Frontend => "web",
        _ => string.Empty,
    };

    public static IReadOnlyList<string> PublishedPorts(RepositoryType type) => type switch
    {
        RepositoryType.Backend => ["15000:8080"],
        RepositoryType.Frontend => ["18000:8082"],
        _ => [],
    };
}
