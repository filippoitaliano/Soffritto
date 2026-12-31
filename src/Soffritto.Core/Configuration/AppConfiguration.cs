using System.Text.Json.Serialization;

namespace Soffritto.Core.Configuration;

/// <summary>The type of a catalog repository: decides fields, card and tools.</summary>
public enum RepositoryType
{
    Backend,
    Frontend,
    App,
    Generic,
}

public enum AzureAuthentication
{
    /// <summary>The Windows user running the app, with no secrets to keep.</summary>
    Windows,

    /// <summary>Personal access token, like the Azure DevOps MCP server.</summary>
    Pat,
}

/// <summary>
/// The configuration of the whole product: the repository catalog, the environments that
/// include them, where the clones live and Azure DevOps. The app, VSIX, CLI and MCP read the same file
/// (see <see cref="ConfigurationFiles"/>).
/// </summary>
public sealed partial class AppConfiguration
{
    public const int CurrentSchemaVersion = 2;

    /// <summary>Placeholder for the environment number in clone folder names and in tunnel Descriptions.</summary>
    public const string NumberPlaceholder = "{n}";

    public const int MaxEnvironmentNumber = 99;

    [JsonPropertyOrder(-2)]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>The folder that holds the clones of all environments.</summary>
    [JsonPropertyOrder(-1)]
    public string Root { get; set; } = string.Empty;

    /// <summary>The repository catalog, in order: it is the order of the cards in the columns.</summary>
    [JsonPropertyOrder(1)]
    public List<RepositoryConfiguration> Repositories { get; set; } = [];

    [JsonPropertyOrder(2)]
    public List<EnvironmentDefinition> Environments { get; set; } = [];

    [JsonPropertyOrder(3)]
    public AzureDevOpsConfiguration AzureDevOps { get; set; } = new();

    [JsonPropertyOrder(4)]
    public DockerConfiguration Docker { get; set; } = new();

    [JsonPropertyOrder(5)]
    public TunnelPoolConfiguration TunnelPool { get; set; } = new();

    /// <summary>Compose files separated by ';', trimmed, without empty entries.</summary>
    public static IReadOnlyList<string> ComposeFilesOf(string compose)
        => compose.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The Docker environments, by increasing number.</summary>
    [JsonIgnore]
    public IEnumerable<EnvironmentDefinition> DockerEnvironments
        => Environments.Where(e => e.Kind == EnvironmentKind.Docker).OrderBy(e => e.Number);

    /// <summary>The folder for the worktrees and source clones of Docker environments.</summary>
    [JsonIgnore]
    public string DockerWorktreeRoot
        => Docker.WorktreeRoot is { Length: > 0 } folder ? folder : DockerDefaults.WorktreeRoot(Root);

    /// <summary>The backends with a database seed, in catalog order: each seed is verified and aligned on its own.</summary>
    public IReadOnlyList<BackendConfiguration> SeedBackends()
        => Repositories.OfType<BackendConfiguration>().Where(b => b.Seed is not null).ToList();

    /// <summary>The backend with that id, if it has a seed.</summary>
    public BackendConfiguration? SeedBackend(string id) => Repository(id) is BackendConfiguration { Seed: not null } backend ? backend : null;

    /// <summary>
    /// The backend whose seed gives a Docker environment its database: the one recorded at creation.
    /// Environments created before it was recorded all started from the first backend of the catalog,
    /// and their containers still hold that database.
    /// </summary>
    public BackendConfiguration? SeedBackendOf(EnvironmentDefinition environment)
        => environment.SeedBackend is { } id
            ? SeedBackend(id)
            : (Primary(RepositoryType.Backend) as BackendConfiguration) is { Seed: not null } first ? first : OwnSeedBackend(environment);

    /// <summary>
    /// The backend whose seed a new Docker environment starts from: its own, or the first one of the
    /// catalog if its own has none (backends that share a database). Null if there is no seed for it.
    /// </summary>
    public BackendConfiguration? SeedBackendForNew(EnvironmentDefinition environment)
        => !HasManagedDatabase(environment)
            ? null
            : OwnSeedBackend(environment) ?? ((Primary(RepositoryType.Backend) as BackendConfiguration) is { Seed: not null } first ? first : null);

    private BackendConfiguration? OwnSeedBackend(EnvironmentDefinition environment)
        => RepositoriesOf(environment).FirstOrDefault(r => r.IsPrimary && r.Type == RepositoryType.Backend)?.Repository is BackendConfiguration { Seed: not null } own ? own : null;

    /// <summary>The database of a Docker environment: its backend's seed, or a default SQL Server one.</summary>
    public SlotDatabase SlotDatabase(EnvironmentDefinition environment) => (SeedBackendOf(environment)?.Seed ?? new SeedConfiguration()).Database;

    /// <summary>The template environment: the chosen one, or the first local one; null without local environments.</summary>
    public int? TemplateNumber()
        => Docker.TemplateEnvironment ?? LocalEnvironments.Select(e => (int?)e.Number).FirstOrDefault();

    /// <summary>
    /// The repositories of a Docker environment that run in a container: the primary backend and
    /// frontend, and every generic repository that names its compose service (docker.service).
    /// </summary>
    public IReadOnlyList<EnvironmentRepository> ContainerizedOf(EnvironmentDefinition environment)
        => environment.Kind == EnvironmentKind.Docker
            ? RepositoriesOf(environment).Where(r => (r.IsPrimary && r.Type is RepositoryType.Backend or RepositoryType.Frontend) || IsGenericService(r.Repository)).ToList()
            : [];

    /// <summary>A generic repository that runs in a compose service of Docker environments.</summary>
    public static bool IsGenericService(RepositoryConfiguration repository)
        => repository is GenericRepoConfiguration && repository.Docker?.Service is { Length: > 0 };

    /// <summary>A generic repository in a container with a port of its own (a mapping without service=): it can get a pool port.</summary>
    public static bool IsPublishedGenericService(RepositoryConfiguration repository)
        => IsGenericService(repository) && repository.DockerPublishedPorts.Any(p => PortMapping.TryParse(p, out var m) && m.Service is null);

    /// <summary>
    /// The repository whose compose file a Docker environment runs: the primary backend, as always,
    /// or without it the first included repository that names a compose file. Null if none.
    /// </summary>
    public EnvironmentRepository? ComposeOwnerOf(EnvironmentDefinition environment)
    {
        var included = RepositoriesOf(environment);
        return included.FirstOrDefault(r => r.IsPrimary && r.Type == RepositoryType.Backend)
            ?? included.FirstOrDefault(r => r.Repository.Docker?.Compose is { Length: > 0 });
    }

    /// <summary>A Docker environment has a database managed by Soffritto (seed, guards, migrations) when it includes the primary backend.</summary>
    public bool HasManagedDatabase(EnvironmentDefinition environment)
        => RepositoriesOf(environment).Any(r => r.IsPrimary && r.Type == RepositoryType.Backend);

    /// <summary>The host ports of a Docker environment: the database and those published by the containerized repositories.</summary>
    public IReadOnlyList<SlotPort> PortsOf(EnvironmentDefinition environment)
    {
        var ports = new List<SlotPort>();
        if (environment.Kind != EnvironmentKind.Docker)
        {
            return ports;
        }

        if (HasManagedDatabase(environment))
        {
            var database = SlotDatabase(environment);
            ports.Add(new SlotPort(database.Service, Docker.DatabasePortBase + environment.Number, database.ContainerPort));
        }

        // The compose owner publishes the ports of the services that are no catalog entry (service=base:port).
        var containerized = ContainerizedOf(environment);
        var publishers = ComposeOwnerOf(environment) is { } owner && !containerized.Any(r => ReferenceEquals(r.Repository, owner.Repository))
            ? containerized.Append(owner)
            : containerized;
        foreach (var repository in publishers)
        {
            var isContainer = containerized.Any(r => ReferenceEquals(r.Repository, repository.Repository));
            foreach (var text in repository.Repository.DockerPublishedPorts)
            {
                if (PortMapping.TryParse(text, out var mapping) && (mapping.Service is not null || isContainer))
                {
                    ports.Add(new SlotPort(mapping.Service ?? repository.Repository.DockerService, mapping.HostPort(environment.Number), mapping.Container));
                }
            }
        }

        return ports;
    }

    /// <summary>The first backend in the catalog: the one VSIX and CLI work on.</summary>
    [JsonIgnore]
    public BackendConfiguration Backend => Primary(RepositoryType.Backend) as BackendConfiguration ?? new BackendConfiguration();

    /// <summary>The local environments, i.e. the ones the grid shows, by increasing number.</summary>
    [JsonIgnore]
    public IEnumerable<EnvironmentDefinition> LocalEnvironments
        => Environments.Where(e => e.Kind == EnvironmentKind.Local).OrderBy(e => e.Number);

    /// <summary>The numbers of the local environments, increasing.</summary>
    [JsonIgnore]
    public IEnumerable<int> Numbers => LocalEnvironments.Select(e => e.Number);

    public EnvironmentDefinition? Environment(int number) => Environments.FirstOrDefault(e => e.Number == number);

    public RepositoryConfiguration? Repository(string id)
        => Repositories.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The first catalog repository of that type; generic repositories have no primary.</summary>
    public RepositoryConfiguration? Primary(RepositoryType type)
        => type == RepositoryType.Generic ? null : Repositories.FirstOrDefault(r => r.Type == type);

    /// <summary>
    /// The repositories included in the environment, in catalog order. The first of each type (generic
    /// ones excluded) is the primary: it keeps the historical console and tunnel names.
    /// </summary>
    public IReadOnlyList<EnvironmentRepository> RepositoriesOf(EnvironmentDefinition environment)
    {
        var seen = new HashSet<RepositoryType>();
        var result = new List<EnvironmentRepository>();
        foreach (var repository in Repositories)
        {
            if (!environment.Repositories.Contains(repository.Id, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var isPrimary = repository.Type != RepositoryType.Generic && seen.Add(repository.Type);
            result.Add(new EnvironmentRepository(repository, environment, FolderOf(repository, environment), isPrimary)
            {
                ClonePath = ClonePathOf(repository, environment),
            });
        }

        return result;
    }

    /// <summary>The primary repository of that type in environment N; null if the environment includes none.</summary>
    public EnvironmentRepository? PrimaryOf(RepositoryType type, int number)
        => Environment(number) is { } environment
            ? RepositoriesOf(environment).FirstOrDefault(r => r.IsPrimary && r.Type == type)
            : null;

    /// <summary>The entry's working folder in the environment: the clone, or for a part its folder inside the owner's clone.</summary>
    public string FolderOf(RepositoryConfiguration repository, EnvironmentDefinition environment)
        => OwnerOf(repository) is { } owner
            ? Path.Combine(ClonePathOf(owner, environment), repository.PartPath ?? string.Empty)
            : ClonePathOf(repository, environment);

    /// <summary>The folder of the clone the entry lives in: its own, or its owner's for a part.</summary>
    public string ClonePathOf(RepositoryConfiguration repository, EnvironmentDefinition environment)
    {
        var folder = (OwnerOf(repository) ?? repository).Folder;
        return environment.Kind == EnvironmentKind.Docker
            ? Path.Combine(environment.Root ?? DockerWorktreeRoot, WorktreeFolder(folder, environment.Number.ToString()))
            : Path.Combine(environment.Root ?? Root, Resolve(folder, environment.Number));
    }

    /// <summary>
    /// The worktree's folder name: <paramref name="folder"/> with {n} replaced, or followed by the number when it has
    /// no {n}. A single local clone keeps its plain name, while the worktrees sit side by side and each needs its own.
    /// </summary>
    public static string WorktreeFolder(string folder, string value)
        => folder.Contains(NumberPlaceholder, StringComparison.OrdinalIgnoreCase)
            ? Resolve(folder, value)
            : $"{Path.TrimEndingDirectorySeparator(folder)}-{value}";

    /// <summary>The entry that owns a part's clone; null for an entry that is not a part (or whose owner is missing or is itself a part).</summary>
    public RepositoryConfiguration? OwnerOf(RepositoryConfiguration repository)
        => repository.PartOf is { } id && Repository(id) is { IsPart: false } owner && !ReferenceEquals(owner, repository) ? owner : null;

    /// <summary>The entry that holds the clone: the owner for a part, the entry itself otherwise. Source clone and development branch are read there.</summary>
    public RepositoryConfiguration CloneEntryOf(RepositoryConfiguration repository) => OwnerOf(repository) ?? repository;

    /// <summary>The parts that live in this entry's clone.</summary>
    public IReadOnlyList<RepositoryConfiguration> PartsOf(RepositoryConfiguration repository)
        => Repositories.Where(r => r.IsPart && ReferenceEquals(OwnerOf(r), repository)).ToList();

    /// <summary>Replaces {n} with the environment number.</summary>
    public static string Resolve(string template, int number) => Resolve(template, number.ToString());

    /// <summary>Replaces {n} with any value (e.g. "seed" for the seed worktree).</summary>
    public static string Resolve(string template, string value)
        => template.Replace(NumberPlaceholder, value, StringComparison.OrdinalIgnoreCase);

    /// <summary>The local environment whose primary backend is in that folder, if any.</summary>
    public int? EnvironmentOfBackend(string backendPath)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(backendPath));
        foreach (var number in Numbers)
        {
            if (PrimaryOf(RepositoryType.Backend, number) is { } backend
                && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(backend.Path)), full, StringComparison.OrdinalIgnoreCase))
            {
                return number;
            }
        }

        return null;
    }

    /// <summary>
    /// The environment, local or Docker, whose primary backend is in that folder, with that
    /// backend; null if none. Unlike <see cref="EnvironmentOfBackend"/> it also covers
    /// the worktrees of Docker environments.
    /// </summary>
    public (EnvironmentDefinition Environment, EnvironmentRepository Backend)? BackendEnvironmentOf(string backendPath)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(backendPath));
        foreach (var environment in Environments.OrderBy(e => e.Number))
        {
            if (PrimaryOf(RepositoryType.Backend, environment.Number) is { } backend
                && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(backend.Path)), full, StringComparison.OrdinalIgnoreCase))
            {
                return (environment, backend);
            }
        }

        return null;
    }

    /// <summary>From a primary backend's folder, why schema writes are refused (null: allowed).</summary>
    public string? SchemaLockOfBackend(string backendPath)
        => EnvironmentOfBackend(backendPath) is { } number ? Environment(number)?.SchemaLockReason : null;

    public ProbeOptions ToProbeOptions() => ToProbeOptions(Backend);

    public static ProbeOptions ToProbeOptions(BackendConfiguration backend) => new(
        backend.Contexts
            .Select(c => new ContextDefinition(c.Name, c.Migrations, c.Project, c.StartupProject))
            .ToList(),
        backend.AppSettings.ToList(),
        backend.ConnectionStringName);

    /// <summary>The first-run configuration: empty backend, frontend and app, one environment.</summary>
    public static AppConfiguration CreateDefault() => new()
    {
        Repositories =
        [
            new BackendConfiguration
            {
                Id = "backend",
                DevTunnel = new DevTunnelConfiguration(),
            },
            new FrontendConfiguration
            {
                Id = "frontend",
                DevTunnel = new DevTunnelConfiguration(),
            },
            new AppRepoConfiguration { Id = "app" },
        ],
        Environments = [new EnvironmentDefinition { Number = 1, Repositories = ["backend", "frontend", "app"] }],
    };

    /// <summary>The errors that prevent using the configuration, worded for the user.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(Root))
        {
            errors.Add("The clones folder is missing.");
        }
        else if (!Path.IsPathFullyQualified(Root))
        {
            errors.Add("The clones folder must be a full path (e.g. C:\\Dev).");
        }

        ValidateRepositories(errors);
        ValidateEnvironments(errors);
        ValidateTunnels(errors);
        ValidateDocker(errors);

        if (AzureDevOps.IsConfigured)
        {
            if (!Uri.TryCreate(AzureDevOps.CollectionUrl, UriKind.Absolute, out _))
            {
                errors.Add("The Azure DevOps collection URL is not a valid address.");
            }

            if (string.IsNullOrWhiteSpace(AzureDevOps.Project))
            {
                errors.Add("The Azure DevOps project is missing.");
            }
        }

        return errors;
    }

    /// <summary>
    /// Configurations that are allowed but worth knowing about, worded for the user: they do not prevent saving.
    /// </summary>
    public IReadOnlyList<string> Warnings()
    {
        var warnings = new List<string>();

        foreach (var environment in Environments.OrderBy(e => e.Number))
        {
            var included = RepositoriesOf(environment);

            foreach (var group in included.Where(r => r.Type != RepositoryType.Generic).GroupBy(r => r.Type).Where(g => g.Count() > 1))
            {
                var primary = group.First(r => r.IsPrimary);
                var other = group.First(r => !r.IsPrimary);
                warnings.Add($"Environment {environment.Number}: several repositories of type {TypeName(group.Key)} ({string.Join(", ", group.Select(r => r.Id))}): the primary is {primary.Id}, the others use derived names ({ServiceOf(group.Key)}-{other.Key}...).");
            }

            if (environment.Kind == EnvironmentKind.Docker
                && included.FirstOrDefault(r => r.IsPrimary && r.Type == RepositoryType.Backend) is { } dockerBackend
                && !(dockerBackend.Repository.Env?.ContainerExclude ?? []).Any(p => p.Length > 0 && "Kestrel:".StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            {
                warnings.Add($"Environment {environment.Number}: no containerExclude prefix of {dockerBackend.Id} covers Kestrel:, so the template environment's Kestrel endpoints reach the container and override the Dockerfile's port 8080.");
            }

            foreach (var primary in included.Where(r => r.IsPrimary))
            {
                if (Primary(primary.Type) is { } first && !ReferenceEquals(first, primary.Repository)
                    && !included.Any(r => ReferenceEquals(r.Repository, first)))
                {
                    warnings.Add($"Environment {environment.Number} uses {primary.Id} as its {TypeName(primary.Type)}, not {first.Id} (the first in the catalog): VSIX and CLI on this environment use the settings of {first.Id}.");
                }
            }
        }

        if (Repositories.Count(r => r.Type == RepositoryType.Backend) > 1)
        {
            warnings.Add("With more than one backend, open the VSIX only on an environment's primary backend: on another backend its consoles would take the primary's kestrel-N marker.");
        }

        foreach (var repository in Repositories)
        {
            warnings.AddRange(TypeWarnings(repository));
        }

        return warnings;
    }

    // The fields a type needs to do its job: allowed empty (the file stays valid), but worth knowing about.
    private static IEnumerable<string> TypeWarnings(RepositoryConfiguration repository)
    {
        var name = repository.Id;
        switch (repository)
        {
            case BackendConfiguration backend when backend.ApiProject.Trim().Length == 0:
                yield return $"Backend {name} has no API project: the card's start cannot run Kestrel.";
                break;

            case FrontendConfiguration frontend:
                if (frontend.StartCommand.Trim().Length == 0)
                {
                    yield return $"Frontend {name} has no start command: the card's start has nothing to run.";
                }

                if (frontend.DevServerDefaultPort is < 1 or > 65535)
                {
                    yield return $"Frontend {name}: the default dev server port ({frontend.DevServerDefaultPort}) is not a port (1-65535).";
                }

                break;

            case AppRepoConfiguration app when app.StartCommand.Trim().Length == 0:
                yield return $"App {name} has no start command: the card's start has nothing to run.";
                break;

            case GenericRepoConfiguration { StartCommand: null, Process: { Length: > 0 } }:
                yield return $"Generic repository {name} has a process but no start command: the process is used only to recognise a running service.";
                break;
        }
    }

    public static string TypeName(RepositoryType type) => type switch
    {
        RepositoryType.Backend => "backend",
        RepositoryType.Frontend => "frontend",
        RepositoryType.App => "app",
        _ => "generic",
    };

    private static string ServiceOf(RepositoryType type) => type switch
    {
        RepositoryType.Backend => "kestrel",
        RepositoryType.Frontend => "frontend",
        _ => "app",
    };

    private void ValidateRepositories(List<string> errors)
    {
        if (Repositories.Count == 0)
        {
            errors.Add("The catalog has no repositories: add at least one.");
        }

        foreach (var repository in Repositories)
        {
            var name = repository.Id.Length > 0 ? repository.Id : "(no id)";
            if (!IdPattern().IsMatch(repository.Id))
            {
                errors.Add($"The id \"{repository.Id}\" is not valid: lowercase letters, digits and hyphens, starting with a letter, at most 24 characters.");
            }

            if (repository.IsPart)
            {
                ValidatePart(repository, name, errors);
            }
            else if (repository.PartPath is not null)
            {
                errors.Add($"Repository {name} has a path but is not a part: path is the folder of a part inside the clone of the entry named in partOf.");
            }

            if (repository.DevelopmentBranch is { } branch && (!GitConventions.IsBranchName(branch) || branch.StartsWith("origin/", StringComparison.Ordinal)))
            {
                errors.Add($"The development branch of {name} is not a valid branch name ({branch}): write it without origin/, e.g. main.");
            }

            ValidateExtraCommands(repository, name, errors);

            var folder = repository.Folder;
            if (repository.IsPart)
            {
                // The folder is the owner's, checked there.
            }
            else if (string.IsNullOrWhiteSpace(folder))
            {
                errors.Add($"The folder of repository {name} is missing.");
            }
            else if (folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                errors.Add($"The folder of repository {name} contains invalid characters.");
            }
            else if (LocalEnvironmentsIncluding(repository) > 1 && !folder.Contains(NumberPlaceholder, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"The folder of repository {name} must contain {NumberPlaceholder}: it is in more than one local environment, and the folders would be the same.");
            }

            if (repository is BackendConfiguration backend)
            {
                foreach (var context in backend.Contexts)
                {
                    if (string.IsNullOrWhiteSpace(context.Name) || string.IsNullOrWhiteSpace(context.Migrations)
                        || string.IsNullOrWhiteSpace(context.Project) || string.IsNullOrWhiteSpace(context.StartupProject))
                    {
                        errors.Add($"Context \"{context.Name}\" of {name} has empty fields: name, migrations, project and startup project are all required.");
                    }
                }
            }
        }

        foreach (var duplicate in Repositories.Where(r => r.Id.Length > 0).GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            errors.Add($"The id \"{duplicate.Key}\" appears more than once in the catalog.");
        }
    }

    private static void ValidateExtraCommands(RepositoryConfiguration repository, string name, List<string> errors)
    {
        foreach (var entry in ExtraCommand.Entries(repository))
        {
            if (string.IsNullOrWhiteSpace(entry.Command))
            {
                errors.Add(entry.Name is { } unnamed ? $"The extra command \"{unnamed}\" of {name} has no command." : $"An extra command of {name} is empty.");
            }

            // The name ends up in the console's title, on a cmd command line.
            if (entry.Name is { } written && written.IndexOfAny(['"', '&', '|', '<', '>', '^', '%']) >= 0)
            {
                errors.Add($"The name of the extra command \"{written}\" of {name} cannot contain \" & | < > ^ %.");
            }
        }

        foreach (var duplicate in ExtraCommand.Of(repository).GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            errors.Add($"Repository {name} has more than one extra command named \"{duplicate.Key}\": give each its own name (without one, a command is named after its last word).");
        }
    }

    private void ValidatePart(RepositoryConfiguration part, string name, List<string> errors)
    {
        var ownerId = part.PartOf!;
        if (Repository(ownerId) is not { } owner || ReferenceEquals(owner, part))
        {
            errors.Add($"Repository {name} is a part of \"{ownerId}\", which is not another entry of the catalog.");
        }
        else if (owner.IsPart)
        {
            errors.Add($"Repository {name} is a part of {owner.Id}, which is itself a part: name the entry that owns the clone ({owner.PartOf}).");
        }

        if (part.PartPath is not { } path)
        {
            errors.Add($"Part {name} has no path: the folder of the part inside the clone, e.g. src/web.");
        }
        else if (!IsRelativeInside(path))
        {
            errors.Add($"The path of part {name} must be relative to the clone's root, without '..' or a drive ({path}).");
        }

        if (part.Folder.Length > 0 || part.CloneUrl.Trim().Length > 0 || part.SourceClone is { Length: > 0 } || part.DevelopmentBranch is not null)
        {
            errors.Add($"Part {name} takes clone URL, folder, source clone and development branch from {ownerId}: leave them empty.");
        }
    }

    private void ValidateEnvironments(List<string> errors)
    {
        if (Environments.Count == 0)
        {
            errors.Add("At least one environment is required.");
        }

        foreach (var environment in Environments)
        {
            if (environment.Number is < 1 or > MaxEnvironmentNumber)
            {
                errors.Add($"Environment {environment.Number} is out of range: numbers go from 1 to {MaxEnvironmentNumber}.");
            }

            if (environment.Repositories.Count == 0)
            {
                errors.Add($"Environment {environment.Number} does not include any repository.");
            }

            foreach (var id in environment.Repositories.Where(id => Repository(id) is null))
            {
                errors.Add($"Environment {environment.Number} includes \"{id}\", which is not in the catalog.");
            }

            foreach (var part in environment.Repositories.Select(Repository).OfType<RepositoryConfiguration>().Where(r => r.IsPart && OwnerOf(r) is { } owner && !environment.Repositories.Contains(owner.Id, StringComparer.OrdinalIgnoreCase)))
            {
                errors.Add($"Environment {environment.Number} includes the part {part.Id} but not {part.PartOf}, which owns its clone: include {part.PartOf} too.");
            }

            if (environment.Root is { } root && !Path.IsPathFullyQualified(root))
            {
                errors.Add($"The folder of environment {environment.Number} must be a full path.");
            }

            if (environment.ProtectedDatabase && environment.Kind == EnvironmentKind.Docker)
            {
                errors.Add($"Environment {environment.Number} is a Docker environment: it always has its own database and cannot be protected.");
            }
        }

        foreach (var duplicate in Environments.GroupBy(e => e.Number).Where(g => g.Count() > 1))
        {
            errors.Add($"Environment number {duplicate.Key} appears more than once.");
        }

        if (Path.IsPathFullyQualified(Root))
        {
            var folders = Environments
                .Where(e => e.Root is null || Path.IsPathFullyQualified(e.Root))
                .SelectMany(e => RepositoriesOf(e))
                .Where(r => (OwnerOf(r.Repository) ?? r.Repository).Folder.Length > 0 && r.Path.IndexOfAny(Path.GetInvalidPathChars()) < 0)
                .GroupBy(r => Path.GetFullPath(r.Path), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            if (folders.Count > 0)
            {
                errors.Add($"Two repositories would end up in the same folder: {string.Join(", ", folders)}. If one is part of the other's clone (a monorepo), make it a part (partOf and path).");
            }
        }
    }

    private void ValidateTunnels(List<string> errors)
    {
        foreach (var repository in Repositories)
        {
            if (repository.DevTunnel is not { } tunnel)
            {
                continue;
            }

            var name = repository.Id;
            foreach (var port in tunnel.Ports ?? [])
            {
                if (port.Number is < 1 or > 65535 || port.Protocol is not ("http" or "https"))
                {
                    errors.Add($"The dev tunnel of {name} has an invalid port ({port.Number}/{port.Protocol}): number between 1 and 65535, protocol http or https.");
                }
            }

            if (repository.Type == RepositoryType.Generic && (tunnel.Ports is null || tunnel.Ports.Count == 0))
            {
                errors.Add($"The dev tunnel of generic repository {name} has no ports: for generic repositories they must be written by hand.");
            }
        }
    }

    private void ValidateDocker(List<string> errors)
    {
        if (Docker.WorktreeRoot.Length > 0 && !Path.IsPathFullyQualified(Docker.WorktreeRoot))
        {
            errors.Add("The Docker worktree folder must be a full path.");
        }

        if (Docker.DatabasePortBase is < 1 or > 65535 - MaxEnvironmentNumber)
        {
            errors.Add($"The database port base ({Docker.DatabasePortBase}) is out of range: between 1 and {65535 - MaxEnvironmentNumber}.");
        }

        if (Docker.TemplateEnvironment is { } template && Environment(template) is not { Kind: EnvironmentKind.Local })
        {
            errors.Add($"Template environment {template} is not a local environment.");
        }

        foreach (var repository in Repositories)
        {
            ValidateDockerService(repository, errors);
            ValidateEnv(repository, errors);
            ValidateSeed(repository, errors);
        }

        ValidatePortRanges(errors);

        for (var i = 0; i < TunnelPool.Tunnels.Count; i++)
        {
            var tunnel = TunnelPool.Tunnels[i];
            if (string.IsNullOrWhiteSpace(tunnel.Description) || tunnel.Description.Any(char.IsWhiteSpace))
            {
                errors.Add($"Pool tunnel {i + 1} has an empty Description or one with spaces.");
            }

            if (string.IsNullOrWhiteSpace(tunnel.Label) || tunnel.Label.Any(char.IsWhiteSpace) || tunnel.Label.Contains(','))
            {
                errors.Add($"Pool tunnel {i + 1} has an empty Label or one with spaces or commas.");
            }
        }

        foreach (var duplicate in TunnelPool.Tunnels.Where(t => t.Description.Length > 0).GroupBy(t => t.Description, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            errors.Add($"Description {duplicate.Key} appears more than once in the tunnel pool.");
        }

        foreach (var environment in DockerEnvironments)
        {
            ValidateDockerEnvironment(environment, errors);
        }
    }

    private void ValidateDockerEnvironment(EnvironmentDefinition environment, List<string> errors)
    {
        var number = environment.Number;
        var included = RepositoriesOf(environment);
        // Without the backend the compose file lives in another repository and the database is a plain
        // compose service: no seed, no guards, no migrations by Soffritto.
        if (included.FirstOrDefault(r => r.IsPrimary && r.Type == RepositoryType.Backend) is not { Repository: BackendConfiguration backend })
        {
            if (ComposeOwnerOf(environment) is null)
            {
                errors.Add($"Docker environment {number} has no compose file: include the backend, or a repository with a compose file (docker.compose).");
            }
        }
        else
        {
            if (backend.DockerCompose.Length == 0 || backend.DockerDockerfile.Length == 0)
            {
                errors.Add($"Docker environment {number}: backend {backend.Id} has no compose file or Dockerfile.");
            }

            var connection = $"ConnectionStrings:{backend.ConnectionStringName}";
            if (backend.Env?.Slot.FirstOrDefault(v => string.Equals(v.Name, connection, StringComparison.OrdinalIgnoreCase)) is not { } variable
                || string.IsNullOrWhiteSpace(variable.Local) || string.IsNullOrWhiteSpace(variable.Container))
            {
                errors.Add($"Docker environment {number}: the per-slot variable {connection} of backend {backend.Id} is missing or empty (both local and container values are required: without them the slot database is not guaranteed).");
            }

            if (SeedBackendOf(environment) is null)
            {
                errors.Add(environment.SeedBackend is { } seedId && !string.Equals(seedId, backend.Id, StringComparison.OrdinalIgnoreCase)
                    ? $"Docker environment {number}: its database comes from the seed of {seedId}, which is no longer in the catalog or has no seed. Destroy the environment first."
                    : $"Docker environment {number}: backend {backend.Id} has no database seed.");
            }
        }

        foreach (var frontend in included.Where(r => r.IsPrimary && r.Type == RepositoryType.Frontend && r.Repository.DockerDockerfile.Length == 0))
        {
            errors.Add($"Docker environment {number}: frontend {frontend.Id} has no Dockerfile.");
        }

        // A part lives in its owner's worktree: folder and source clone are the owner's.
        foreach (var repository in included.Where(r => !r.IsPart))
        {
            if (string.IsNullOrWhiteSpace(repository.Repository.SourceClone))
            {
                errors.Add($"Docker environment {number}: {repository.Id} has no source clone.");
            }
        }

        if (TemplateNumber() is null)
        {
            errors.Add("Docker environments read constants and secrets from a local template environment: there is none.");
        }
    }

    private static void ValidateDockerService(RepositoryConfiguration repository, List<string> errors)
    {
        var name = repository.Id;
        if (repository.SourceClone is { Length: > 0 } source && !Path.IsPathFullyQualified(source))
        {
            errors.Add($"The source clone of {name} must be a full path.");
        }

        if (repository.Docker is not { } docker)
        {
            return;
        }

        foreach (var (field, value) in ComposeFilesOf(docker.Compose).Select(f => ("compose", f)).Append(("Dockerfile", docker.Dockerfile)))
        {
            if (value.Length > 0 && !IsRelativeInside(value))
            {
                errors.Add($"The {field} of {name} must be a path relative to the repository root, without '..' or a drive ({value}).");
            }
        }

        if (docker.FilesFallback.Length > 0 && !Path.IsPathFullyQualified(docker.FilesFallback))
        {
            errors.Add($"The fallback Docker files folder of {name} must be a full path.");
        }

        if (docker.Migrator is not null && repository.Type != RepositoryType.Backend && docker.Compose.Length == 0)
        {
            errors.Add($"The migrator service belongs to the repository with the compose file, not to {name}.");
        }

        foreach (var port in docker.PublishedPorts.Where(p => !PortMapping.TryParse(p, out _)))
        {
            errors.Add($"The published port \"{port}\" of {name} is not valid: use base:container port (e.g. 15000:8080).");
        }

        foreach (var file in docker.LocalFiles)
        {
            if (!IsRelativeInside(file))
            {
                errors.Add($"The local file \"{file}\" of {name} must be a path relative to the repository root.");
            }
            else if (repository.Env is { } env
                && (SamePath(file, env.Target) || (env.Secrets is { } secrets && SamePath(Path.GetFileName(file), Path.GetFileName(secrets.Source)))))
            {
                errors.Add($"The local file \"{file}\" of {name} is written by the env adapter (target or secrets source): remove it from the local files.");
            }
        }
    }

    private void ValidateEnv(RepositoryConfiguration repository, List<string> errors)
    {
        if (repository.Env is not { } env)
        {
            return;
        }

        var name = repository.Id;
        if (env.Adapter != EnvAdapterKind.Manual)
        {
            if (string.IsNullOrWhiteSpace(env.Target))
            {
                errors.Add($"The env of {name} has an adapter but no target file.");
            }
            else if (!IsRelativeInside(env.Target))
            {
                errors.Add($"The env target of {name} must be a path relative to the repository root.");
            }
        }

        if (env.ConstantsSource.Length > 0 && !IsRelativeInside(env.ConstantsSource))
        {
            errors.Add($"The constants source of {name} must be a path relative to the repository root.");
        }

        if (env.Secrets is { } secrets)
        {
            if (secrets.Adapter == EnvAdapterKind.Manual)
            {
                errors.Add($"The secrets source of {name} cannot be manual: secrets are not written in setup.");
            }

            if (string.IsNullOrWhiteSpace(secrets.Source))
            {
                errors.Add($"The secrets source of {name} has no file.");
            }
        }

        foreach (var variable in env.Manual.Where(m => string.IsNullOrWhiteSpace(m.Name)))
        {
            errors.Add($"A manual variable of {name} has no name.");
        }

        foreach (var variable in env.Slot)
        {
            if (string.IsNullOrWhiteSpace(variable.Name))
            {
                errors.Add($"A per-slot value of {name} has no name.");
                continue;
            }

            foreach (var placeholder in EnvConfiguration.PlaceholdersIn(variable.Local).Concat(EnvConfiguration.PlaceholdersIn(variable.Container)))
            {
                if (EnvConfiguration.Placeholders.Contains(placeholder, StringComparer.Ordinal))
                {
                    continue;
                }

                var inner = placeholder[1..^1];
                if (inner.StartsWith(EnvConfiguration.PoolUrlPrefix, StringComparison.Ordinal))
                {
                    var id = inner[EnvConfiguration.PoolUrlPrefix.Length..];
                    if (Repository(id) is null)
                    {
                        errors.Add($"The per-slot value {variable.Name} of {name} uses {placeholder}, but {id} is not in the catalog.");
                    }

                    continue;
                }

                errors.Add($"The per-slot value {variable.Name} of {name} uses the unknown placeholder {placeholder}.");
            }

            if (env.Manual.Any(m => string.Equals(m.Name, variable.Name, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"Variable {variable.Name} of {name} is both manual and per slot: keep it in only one list.");
            }
        }
    }

    private static void ValidateSeed(RepositoryConfiguration repository, List<string> errors)
    {
        if (repository.Seed is not { } seed)
        {
            return;
        }

        var name = repository.Id;
        if (repository.Type != RepositoryType.Backend)
        {
            errors.Add($"The database seed belongs only to the backend, not to {name}.");
        }

        var extensions = SeedConfiguration.ExtensionsOf(seed.Kind);
        if (seed.Path.Length > 0
            && (!Path.IsPathFullyQualified(seed.Path) || !extensions.Contains(Path.GetExtension(seed.Path), StringComparer.OrdinalIgnoreCase)))
        {
            errors.Add($"The seed of {name} must be a full path to a {string.Join(" or ", extensions)} file ({seed.Path}).");
        }

        if (seed.Kind == SeedKind.PostgreSql)
        {
            var pg = seed.PostgreSql!;
            if (string.IsNullOrWhiteSpace(pg.Image) || string.IsNullOrWhiteSpace(pg.DatabaseName) || string.IsNullOrWhiteSpace(pg.User) || string.IsNullOrWhiteSpace(pg.Password) || string.IsNullOrWhiteSpace(pg.Service))
            {
                errors.Add($"The seed of {name}: PostgreSQL image, database name, user, password and service are all required.");
            }

            if ($"{pg.DatabaseName}{pg.User}".IndexOfAny(['"', '\'', ';', ' ']) >= 0 || pg.Password.IndexOfAny(['"', ';']) >= 0)
            {
                errors.Add($"The PostgreSQL database name, user or password of the seed of {name} contains characters that are not allowed.");
            }

            return;
        }

        var sql = seed.SqlServer;
        if (string.IsNullOrWhiteSpace(sql.Image) || string.IsNullOrWhiteSpace(sql.DatabaseName) || string.IsNullOrWhiteSpace(sql.Password) || string.IsNullOrWhiteSpace(sql.Service))
        {
            errors.Add($"The seed of {name}: SQL Server image, database name, password and service are all required.");
        }

        if (sql.DatabaseName.IndexOfAny([']', '[', '\'', ';']) >= 0)
        {
            errors.Add($"The database name of the seed of {name} contains characters that are not allowed.");
        }

        if (sql.MemoryLimitMb < 512)
        {
            errors.Add($"The SQL Server memory of the seed of {name} must be at least 512 MB.");
        }
    }

    private void ValidatePortRanges(List<string> errors)
    {
        var ranges = new List<(string Owner, int Base)> { ("database", Docker.DatabasePortBase) };
        foreach (var repository in Repositories.Where(r => r.Docker is not null || DockerEnvironments.Any(e => ContainerizedOf(e).Any(c => ReferenceEquals(c.Repository, r)))))
        {
            foreach (var text in repository.DockerPublishedPorts)
            {
                if (PortMapping.TryParse(text, out var mapping))
                {
                    ranges.Add(($"{repository.Id} {text}", mapping.Base));
                }
            }
        }

        for (var i = 0; i < ranges.Count; i++)
        {
            for (var j = i + 1; j < ranges.Count; j++)
            {
                if (Math.Abs(ranges[i].Base - ranges[j].Base) <= MaxEnvironmentNumber)
                {
                    errors.Add($"The ports of {ranges[i].Owner} and {ranges[j].Owner} overlap: each base covers base+1..base+{MaxEnvironmentNumber}.");
                }
            }
        }
    }

    private static bool IsRelativeInside(string path)
        => !Path.IsPathRooted(path)
            && path.IndexOfAny(Path.GetInvalidPathChars()) < 0
            && !path.Split('/', '\\').Contains("..");

    private static bool SamePath(string a, string b)
    {
        static string Normalize(string path)
        {
            var normalized = path.Replace('/', '\\');
            return normalized.StartsWith(".\\", StringComparison.Ordinal) ? normalized[2..] : normalized;
        }

        return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
    }

    private int LocalEnvironmentsIncluding(RepositoryConfiguration repository)
        => LocalEnvironments.Count(e => e.Repositories.Contains(repository.Id, StringComparer.OrdinalIgnoreCase));

    [System.Text.RegularExpressions.GeneratedRegex(@"^(?=.{1,24}$)[a-z][a-z0-9]*(-[a-z0-9]+)*$")]
    private static partial System.Text.RegularExpressions.Regex IdPattern();
}

/// <summary>
/// A catalog entry: in the file it is a flat object with "type" and the fields of its type
/// (see <see cref="RepositoryConfigurationConverter"/>).
/// </summary>
public abstract class RepositoryConfiguration
{
    /// <summary>The type: written to the file; when reading, the converter uses it to choose the class.</summary>
    [JsonPropertyOrder(-10)]
    public abstract RepositoryType Type { get; }

    /// <summary>Stable identifier in the catalog: used by environments and by derived console and tunnel names.</summary>
    [JsonPropertyOrder(-9)]
    public string Id { get; set; } = string.Empty;

    /// <summary>URL to clone missing folders from; empty = no cloning.</summary>
    [JsonPropertyOrder(-8)]
    public string CloneUrl { get; set; } = string.Empty;

    /// <summary>Name of the folder under the root, with {n} in place of the number; {n} is needed only with several local environments.</summary>
    [JsonPropertyOrder(-7)]
    public string Folder { get; set; } = string.Empty;

    /// <summary>
    /// The branch the work starts from and comes back to; null = <see cref="GitConventions.DefaultDevelopmentBranch"/>.
    /// It must exist on origin. A part follows its owner's.
    /// </summary>
    [JsonPropertyOrder(-7)]
    public string? DevelopmentBranch { get; set => field = NullIfBlank(value); }

    /// <summary>The development branch in force: the written one or the default. Reset goes back to it, new worktree branches start from it, the seed is compared with its migrations.</summary>
    [JsonIgnore]
    public string DevBranch => DevelopmentBranch ?? GitConventions.DefaultDevelopmentBranch;

    /// <summary>The remote-tracking branch of <see cref="DevBranch"/>, e.g. origin/dev.</summary>
    [JsonIgnore]
    public string RemoteDevBranch => GitConventions.RemoteBranch(DevBranch);

    /// <summary>
    /// A part of another entry's clone (a monorepo): the id of the entry that owns the clone. A part
    /// takes clone URL, folder and source clone from it and works in <see cref="PartPath"/>.
    /// </summary>
    [JsonPropertyOrder(-7)]
    public string? PartOf { get; set => field = NullIfBlank(value); }

    /// <summary>A part's folder inside the clone, relative to its root (e.g. src/web).</summary>
    [JsonPropertyOrder(-7)]
    [JsonPropertyName("path")]
    public string? PartPath { get; set => field = NullIfBlank(value); }

    [JsonIgnore]
    public bool IsPart => PartOf is not null;

    /// <summary>The repository's dev tunnel; null = no tunnel.</summary>
    [JsonPropertyOrder(-6)]
    public DevTunnelConfiguration? DevTunnel { get; set; }

    /// <summary>Bare source clone the Docker environments' worktrees are created from.</summary>
    [JsonPropertyOrder(-5)]
    public string? SourceClone { get; set; }

    /// <summary>
    /// Command of the card's accessory button, named after its last word (e.g. regenerating the
    /// APIs, running the tests, building the firmware); empty = no button. Every type can have one.
    /// The short form of <see cref="ExtraCommands"/> for a single command without a name of its own.
    /// </summary>
    [JsonPropertyOrder(48)]
    public string? ExtraCommand { get; set => field = NullIfBlank(value); }

    /// <summary>The accessory commands when they are several or have names; read them with <see cref="Soffritto.Core.ExtraCommand.Of"/>.</summary>
    [JsonPropertyOrder(48)]
    public List<ExtraCommandConfiguration>? ExtraCommands { get; set; }

    /// <summary>The command that prepares a checkout (e.g. installs its dependencies); null = the type's defaults.</summary>
    [JsonPropertyOrder(49)]
    public SetupConfiguration? Setup { get; set; }

    /// <summary>The setup command: the written value or the type's default; empty = the repository has none.</summary>
    [JsonIgnore]
    public string SetupCommand => (Setup?.Command ?? SetupConfiguration.DefaultCommand(Type)).Trim();

    /// <summary>The path that exists once the checkout is prepared, relative to it; empty = never checked.</summary>
    [JsonIgnore]
    public string SetupMarker => (Setup?.Marker ?? SetupConfiguration.DefaultMarker(Type)).Trim();

    /// <summary>The repository's service in Docker environments; null = the type's defaults.</summary>
    [JsonPropertyOrder(50)]
    public DockerServiceConfiguration? Docker { get; set; }

    /// <summary>The repository's variables in Docker environments; null = no managed env.</summary>
    [JsonPropertyOrder(51)]
    public EnvConfiguration? Env { get; set; }

    /// <summary>The database seed (backend only); null = no seed.</summary>
    [JsonPropertyOrder(52)]
    public SeedConfiguration? Seed { get; set; }

    /// <summary>The slot's compose file, relative to the root: the written value or the type's default.</summary>
    [JsonIgnore]
    public string DockerCompose => Docker?.Compose is { Length: > 0 } compose ? compose : DockerDefaults.Compose(Type);

    /// <summary>The compose files, in merge order: <see cref="DockerCompose"/> split at ';'.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> DockerComposeFiles => AppConfiguration.ComposeFilesOf(DockerCompose);

    /// <summary>The Dockerfile, relative to the root and to the context: the written value or the type's default.</summary>
    [JsonIgnore]
    public string DockerDockerfile => Docker?.Dockerfile is { Length: > 0 } dockerfile ? dockerfile : DockerDefaults.Dockerfile(Type);

    [JsonIgnore]
    public string DockerService => Docker?.Service is { Length: > 0 } service ? service : DockerDefaults.Service(Type);

    [JsonIgnore]
    public IReadOnlyList<string> DockerPublishedPorts => Docker?.PublishedPorts is { Count: > 0 } ports ? ports : DockerDefaults.PublishedPorts(Type);

    /// <summary>Optional text fields keep null for "none": an emptied field disappears from the file instead of being written empty.</summary>
    protected static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The repository name on the server (last segment of the URL), to recognize its pull requests.</summary>
    [JsonIgnore]
    public string RepositoryName
    {
        get
        {
            var url = CloneUrl.Trim().TrimEnd('/');
            var name = url[(url.LastIndexOfAny(['/', '\\', ':']) + 1)..];
            return name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        }
    }
}

public sealed class BackendConfiguration : RepositoryConfiguration
{
    [JsonPropertyOrder(-10)]
    public override RepositoryType Type => RepositoryType.Backend;

    /// <summary>The solution the VS button opens, relative to the clone.</summary>
    public string Solution { get; set; } = string.Empty;

    /// <summary>Folder of the project Kestrel starts from (dotnet run), relative to the clone.</summary>
    public string ApiProject { get; set; } = string.Empty;

    /// <summary>Name of the running API process (e.g. MyApp.Web.Api.exe): recognizes Kestrel even when started from Visual Studio.</summary>
    public string ApiProcess { get; set; } = string.Empty;

    public string LaunchProfile { get; set; } = "Kestrel";

    public string ConnectionStringName { get; set; } = "DefaultConnection";

    /// <summary>The appsettings to read the connection string from, in order, relative to the clone.</summary>
    public List<string> AppSettings { get; set; } = [];

    public List<ContextConfiguration> Contexts { get; set; } = [];

}

public sealed class ContextConfiguration
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Migrations folder, relative to the clone.</summary>
    public string Migrations { get; set; } = string.Empty;

    /// <summary>The project that contains the migrations (--project), relative to the clone.</summary>
    public string Project { get; set; } = string.Empty;

    /// <summary>The project with the DbContext configuration (--startup-project), relative to the clone.</summary>
    public string StartupProject { get; set; } = string.Empty;
}

public sealed class FrontendConfiguration : RepositoryConfiguration
{
    [JsonPropertyOrder(-10)]
    public override RepositoryType Type => RepositoryType.Frontend;

    public string StartCommand { get; set; } = "npm run start";

    /// <summary>Env file to read the dev server port from, relative to the clone.</summary>
    public string EnvFile { get; set; } = string.Empty;

    public string DevServerPortVariable { get; set; } = string.Empty;

    public int DevServerDefaultPort { get; set; } = 8080;

    /// <summary>Text in the command line of the dev server's node process (e.g. webpack): tells the dev server apart from the clone's other node processes.</summary>
    public string DevServerProcessHint { get; set; } = string.Empty;
}

public sealed class AppRepoConfiguration : RepositoryConfiguration
{
    [JsonPropertyOrder(-10)]
    public override RepositoryType Type => RepositoryType.App;

    public string StartCommand { get; set; } = string.Empty;

    /// <summary>Bundler command (e.g. Metro); empty = no button.</summary>
    public string BundlerCommand { get; set; } = string.Empty;
}

/// <summary>An accessory command of a repository, with the name its button shows.</summary>
public sealed class ExtraCommandConfiguration
{
    /// <summary>Null = the last word of the command.</summary>
    public string? Name { get; set => field = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); }

    public string Command { get; set; } = string.Empty;
}

/// <summary>
/// How a checkout is prepared before its commands run. A null field takes the type's default
/// (frontend and app: npm ci, checked with node_modules); an empty one turns it off.
/// </summary>
public sealed class SetupConfiguration
{
    /// <summary>The command, run in a console in the checkout folder.</summary>
    public string? Command { get; set; }

    /// <summary>
    /// A path relative to the checkout that exists once it is prepared: in a Docker worktree without
    /// it, the setup command runs before start, bundler and extra command.
    /// </summary>
    public string? Marker { get; set; }

    public static string DefaultCommand(RepositoryType type)
        => type is RepositoryType.Frontend or RepositoryType.App ? "npm ci" : string.Empty;

    public static string DefaultMarker(RepositoryType type)
        => type is RepositoryType.Frontend or RepositoryType.App ? "node_modules" : string.Empty;
}

/// <summary>
/// A repository of any stack: git card, VS Code and optional tunnel. With a start command it also
/// has a service of its own (a Go or Node server, a Python script, a desktop app), started in a
/// console like the other types'; without one it starts nothing, as it always has.
/// </summary>
public sealed class GenericRepoConfiguration : RepositoryConfiguration
{
    [JsonPropertyOrder(-10)]
    public override RepositoryType Type => RepositoryType.Generic;

    /// <summary>The command the card's start button runs in a console, in the clone folder; empty = no service.</summary>
    public string? StartCommand { get; set => field = NullIfBlank(value); }

    /// <summary>
    /// The name of the service's executable (e.g. server.exe, python.exe, MyApp.exe): it is running
    /// when such a process lives in the clone or under the service's console. Empty = any process
    /// under the console (node processes started through npm are recognised that way).
    /// </summary>
    public string? Process { get; set => field = NullIfBlank(value); }
}

/// <summary>
/// The repository can be shared through a tunnel pool port. The description, label and pool keys
/// of the previous model, if still in the file, are ignored and disappear on Save.
/// </summary>
public sealed class DevTunnelConfiguration
{
    /// <summary>The ports to expose; null = the type's ones (Kestrel for the backend, dev server for the frontend).</summary>
    public List<TunnelPortConfiguration>? Ports { get; set; }
}

public sealed class TunnelPortConfiguration
{
    public int Number { get; set; }

    public string Protocol { get; set; } = "http";
}

public sealed class AzureDevOpsConfiguration
{
    /// <summary>URL of the collection or organization, e.g. https://server/tfs/Collection or https://dev.azure.com/org.</summary>
    public string CollectionUrl { get; set; } = string.Empty;

    public string Project { get; set; } = string.Empty;

    public AzureAuthentication Authentication { get; set; } = AzureAuthentication.Windows;

    /// <summary>
    /// Whether the app, the VSIX, the CLI and the MCP use this integration: turning it off keeps the URL,
    /// the project and the PAT where they are, so turning it back on needs no new setup. On for a file
    /// written before this field existed.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The PAT in clear text: accepted only in the imported file, never written by the program.</summary>
    public string? Pat { get; set; }

    /// <summary>The PAT encrypted with DPAPI for the current Windows user: readable only by them, on this machine.</summary>
    public string? PatProtected { get; set; }

    /// <summary>The integration is filled in: the setup validates it and its “Test connection” can use it.</summary>
    [JsonIgnore]
    public bool IsConfigured => !string.IsNullOrWhiteSpace(CollectionUrl);

    /// <summary>The integration is filled in and turned on: only then does anything read from the server.</summary>
    [JsonIgnore]
    public bool IsActive => Enabled && IsConfigured;
}
