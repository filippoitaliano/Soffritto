using System.Text;
using System.Text.Json;
using Soffritto.Core.Configuration;
using Soffritto.Core.Env;

namespace Soffritto.Core.Docker;

/// <summary>
/// The contract between Soffritto and the backend repository's compose file: Docker files in the
/// worktree, slot.env, label override and the slot's docker compose commands.
/// </summary>
public static class ComposeRunner
{
    public const string WebProfile = "web";

    /// <summary>The compose files used with -f, in merge order: the compose owner's (usually the backend), inside its worktree.</summary>
    public static IReadOnlyList<string> ComposePaths(DockerSlot slot)
    {
        var owner = slot.ComposeOwner ?? throw new InvalidOperationException("The slot has no compose file.");
        return owner.Repository.DockerComposeFiles.Select(f => Path.Combine(owner.Path, f)).ToList();
    }

    /// <summary>The -f options of the compose files, without the override.</summary>
    public static string ComposeFileOptions(DockerSlot slot) => string.Join(' ', ComposePaths(slot).Select(f => $"-f \"{f}\""));

    /// <summary>
    /// The Docker files at the worktree root: a versioned (not ignored) file is used; a missing
    /// or ignored one (an earlier copy) is copied from the fallback and excluded from git in the
    /// clone's common folder. One log line per file, without contents. The files in
    /// <paramref name="optional"/> are skipped when neither the worktree nor the fallback has them.
    /// Error or null.
    /// </summary>
    public static async Task<string?> EnsureDockerFilesAsync(
        string worktree,
        string? fallbackFolder,
        IReadOnlyList<string> files,
        Action<string> log,
        CancellationToken ct = default,
        IReadOnlySet<string>? optional = null)
    {
        var isGit = GitDirectory.Exists(worktree);
        if (!isGit)
        {
            log($"{worktree} is not a git worktree: files copied without exclusion");
        }

        foreach (var file in files)
        {
            var target = Path.Combine(worktree, file);
            var present = File.Exists(target);
            if (isGit && present)
            {
                var ignored = await SourceCloneRepository.IsIgnoredAsync(worktree, file, ct).ConfigureAwait(false);
                if (ignored is null)
                {
                    return $"{file}: git check-ignore does not respond in {worktree}";
                }

                if (ignored == false)
                {
                    log($"{file}: using the worktree's own");
                    continue;
                }
            }

            var source = string.IsNullOrWhiteSpace(fallbackFolder) ? null : Path.Combine(fallbackFolder, file);
            if (!present && optional?.Contains(file) == true && (source is null || !File.Exists(source)))
            {
                log($"{file}: none, the build context's .dockerignore applies");
                continue;
            }

            if (source is null || !File.Exists(source))
            {
                return present
                    ? $"{file} in the worktree is an ignored copy and {DisplayFallback(fallbackFolder)} does not have it"
                    : $"{file} found neither in the worktree nor in {DisplayFallback(fallbackFolder)}";
            }

            if (isGit && await SourceCloneRepository.ExcludeAsync(worktree, ["/" + file.Replace('\\', '/')], ct).ConfigureAwait(false) is { } excludeError)
            {
                return excludeError;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
                File.Copy(source, target, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"{file}: copy from {fallbackFolder} failed ({ex.Message})";
            }

            log($"{file} copied from {fallbackFolder}");
        }

        return null;
    }

    /// <summary>
    /// The Docker files of the slot's worktrees: the compose files of the compose owner, the
    /// Dockerfile of every repository in a container (backend, frontend, generic with a Dockerfile).
    /// </summary>
    public static async Task<string?> EnsureSlotFilesAsync(AppConfiguration c, DockerSlot slot, Action<string> log, CancellationToken ct = default)
    {
        foreach (var entry in SlotFileEntries(slot))
        {
            var (root, files, optional) = DockerFilesOf(entry, isComposeOwner: SameId(entry, slot.ComposeOwner));
            if (await EnsureDockerFilesAsync(root, FallbackOf(entry), files, log, ct, optional).ConfigureAwait(false) is { } error)
            {
                return error;
            }
        }

        return null;
    }

    /// <summary>
    /// The Docker files of a containerized repository, relative to the root of its worktree (for a
    /// part, with its path in front): the compose files (backend), the Dockerfile and its
    /// &lt;Dockerfile&gt;.dockerignore, which is optional (the build context's .dockerignore applies without it).
    /// </summary>
    public static (string Root, List<string> Files, IReadOnlySet<string> Optional) DockerFilesOf(EnvironmentRepository entry, bool isComposeOwner)
    {
        var repository = entry.Repository;
        var dockerfile = repository.DockerDockerfile;
        var ignore = $"{dockerfile}.dockerignore";
        List<string> files = dockerfile.Length > 0 ? [dockerfile, ignore] : [];
        if (isComposeOwner)
        {
            files.InsertRange(0, repository.DockerComposeFiles);
        }

        if (repository.PartPath is { } part)
        {
            files = files.Select(f => Path.Combine(part, f)).ToList();
            ignore = Path.Combine(part, ignore);
        }

        return (entry.ClonePath, files, new HashSet<string>([ignore], StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The repositories whose Docker files the slot checks: the compose owner, then those in a container.</summary>
    public static IEnumerable<EnvironmentRepository> SlotFileEntries(DockerSlot slot)
        => (slot.ComposeOwner is { } owner ? [owner] : Array.Empty<EnvironmentRepository>())
            .Concat(slot.Containerized)
            .DistinctBy(e => e.Id, StringComparer.OrdinalIgnoreCase);

    private static bool SameId(EnvironmentRepository a, EnvironmentRepository? b)
        => b is not null && string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);

    /// <summary>The fallback Docker files folder: a part's is a checkout of the whole repository, like its owner's.</summary>
    public static string? FallbackOf(EnvironmentRepository entry) => entry.Repository.Docker?.FilesFallback is { Length: > 0 } folder ? folder : null;

    /// <summary>
    /// slot.env with the contract's variables: contexts, Dockerfiles relative to the context, ports,
    /// container env_files and database. No shared secrets; the SQL password is not one.
    /// </summary>
    public static string? WriteSlotEnv(AppConfiguration c, DockerSlot slot)
    {
        var database = slot.Database;
        var values = new List<(string Name, string Value)>();
        if (slot.Backend is { } backend)
        {
            if (slot.PortOf(backend) is not { } apiPort)
            {
                return "the slot's backend has no published port";
            }

            var web = slot.Frontend;
            var webPort = web is null ? null : slot.PortOf(web);

            // Compose interpolates the web variables even outside the profile: without a frontend
            // they point to the backend, and the web service stays stopped because the profile is not activated.
            values.AddRange(
            [
                ("API_CONTEXT", Slash(backend.Path)),
                ("API_DOCKERFILE", Slash(backend.Repository.DockerDockerfile)),
                ("API_HOST_PORT", apiPort.Host.ToString()),
                ("API_ENV_FILE", Slash(EnvResolver.ContainerEnvPath(slot, backend))),
                ("WEB_CONTEXT", Slash((web ?? backend).Path)),
                ("WEB_DOCKERFILE", Slash((web ?? backend).Repository.DockerDockerfile)),
                ("WEB_HOST_PORT", (webPort ?? apiPort).Host.ToString()),
                ("WEB_ENV_FILE", Slash(EnvResolver.ContainerEnvPath(slot, web ?? backend))),
            ]);
        }

        // Every other repository in a container gets <SERVICE>_CONTEXT, _DOCKERFILE (if it has one) and
        // _ENV_FILE, and every other published port <SERVICE>_HOST_PORT; the names follow the compose service.
        foreach (var entry in slot.Containerized.Where(e => slot.Backend is null || !SameId(e, slot.Backend) && !SameId(e, slot.Frontend)))
        {
            var prefix = VariablePrefix(entry.Repository.DockerService);
            values.Add(($"{prefix}_CONTEXT", Slash(entry.Path)));
            if (entry.Repository.DockerDockerfile is { Length: > 0 } dockerfile)
            {
                values.Add(($"{prefix}_DOCKERFILE", Slash(dockerfile)));
            }

            values.Add(($"{prefix}_ENV_FILE", Slash(EnvResolver.ContainerEnvPath(slot, entry))));
        }

        // With a backend the api, web and database ports already have their variables: its slot.env does not change.
        var named = new[] { slot.ApiService, slot.Backend is null ? null : slot.WebService, slot.HasDatabase ? slot.DatabaseService : null };
        foreach (var port in slot.Ports.Where(p => !named.Contains(p.Service, StringComparer.OrdinalIgnoreCase)).GroupBy(p => p.Service).Select(g => g.First()))
        {
            var name = $"{VariablePrefix(port.Service)}_HOST_PORT";
            if (values.All(v => v.Name != name))
            {
                values.Add((name, port.Host.ToString()));
            }
        }

        if (slot.HasDatabase)
        {
            values.AddRange(
            [
                ("DB_HOST_PORT", slot.DatabasePort.ToString()),
                ("DB_IMAGE", database.Image),
                ("DB_PASSWORD", database.Password),
                ("DB_MEMORY_LIMIT_MB", database.MemoryLimitMb.ToString()),
                ("DB_NAME", database.DatabaseName),
                ("DB_USER", database.User),
            ]);
        }

        // The official image's variables: a compose file that interpolates them (with or without a
        // default) gets the slot database's name, user and password.
        if (slot.HasDatabase && database.Provider == DatabaseProvider.PostgreSql)
        {
            values.Add(("POSTGRES_DB", database.DatabaseName));
            values.Add(("POSTGRES_USER", database.User));
            values.Add(("POSTGRES_PASSWORD", database.Password));
        }

        var text = new StringBuilder();
        foreach (var (name, value) in values)
        {
            if (value.Contains('\'') || value.Contains('\n'))
            {
                return $"{name}: the value contains a single quote or a line break";
            }

            text.Append(name).Append('=').Append(NeedsQuotes(value) ? $"'{value}'" : value).Append('\n');
        }

        try
        {
            Directory.CreateDirectory(slot.ComposeFolder);
            var temporary = slot.SlotEnvPath + ".tmp";
            File.WriteAllText(temporary, text.ToString());
            File.Move(temporary, slot.SlotEnvPath, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"slot.env not written: {ex.Message}";
        }
    }

    /// <summary>
    /// soffritto.override.yaml with the data folder's label on every compose service (from config):
    /// Soffritto adds it, even on an old fallback compose file. A compose file that publishes a port of
    /// the slot was written for it and gets the label only: its other ports and names are its own choice.
    /// Otherwise the override isolates the slot from the other environments: a fixed container_name is
    /// reset (the project names the containers), an image built here gets the project's name too, and every
    /// service publishes exactly its slot ports on 127.0.0.1 (none for a service that has no slot port).
    /// </summary>
    public static async Task<string?> WriteOverrideAsync(DockerSlot slot, CancellationToken ct = default)
    {
        var config = await RunRawAsync(slot, $"{Profile(slot)}config --format json", includeOverride: false, timeoutSeconds: 60, ct: ct).ConfigureAwait(false);
        if (!config.Success)
        {
            return $"docker compose config: {Filter(slot, config.Tail(3))}";
        }

        List<ComposeService> services;
        try
        {
            services = ComposeService.Parse(config.StandardOutput);
        }
        catch (JsonException)
        {
            return "docker compose config --format json: unreadable output";
        }

        var text = new StringBuilder(OverrideText(slot, services));

        // The web's Compose Watch opens only if the compose file declares it for the web service.
        try
        {
            var noWatch = Path.Combine(slot.ComposeFolder, DockerSlot.NoWatchFile);
            if (slot.WebService is { } web && services.FirstOrDefault(s => string.Equals(s.Name, web, StringComparison.Ordinal)) is { HasWatch: false })
            {
                Directory.CreateDirectory(slot.ComposeFolder);
                File.WriteAllText(noWatch, $"the {web} service declares no develop.watch\n");
            }
            else if (File.Exists(noWatch))
            {
                File.Delete(noWatch);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"watch marker not written: {ex.Message}";
        }

        try
        {
            Directory.CreateDirectory(slot.ComposeFolder);
            File.WriteAllText(slot.OverridePath, text.ToString());
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"override not written: {ex.Message}";
        }
    }

    /// <summary>
    /// docker compose -p &lt;project&gt; -f &lt;compose&gt; -f &lt;override&gt; --env-file &lt;slot.env&gt;
    /// [--profile web] &lt;subcommand&gt;, from the slot folder. The lines go through a filter
    /// that strips the values of the slot's env_files (a malformed env_file prints them).
    /// </summary>
    public static async Task<ProcessOutcome> RunAsync(
        DockerSlot slot,
        string subcommand,
        bool web = false,
        Action<string>? log = null,
        int timeoutSeconds = 1800,
        CancellationToken ct = default)
    {
        var filter = SecretFilter(slot);
        var outcome = await RunRawAsync(
            slot,
            $"{(web ? $"--profile {WebProfile} " : string.Empty)}{subcommand}",
            includeOverride: true,
            timeoutSeconds,
            log is null ? null : line => log(filter(line)),
            ct).ConfigureAwait(false);
        return outcome with { StandardOutput = filter(outcome.StandardOutput), StandardError = filter(outcome.StandardError) };
    }

    /// <summary>config --quiet with both files: a missing variable gives a clear error. Error or null.</summary>
    public static async Task<string?> ValidateAsync(DockerSlot slot, CancellationToken ct = default)
    {
        var config = await RunAsync(slot, "config --quiet", slot.HasContainerizedFrontend, timeoutSeconds: 60, ct: ct).ConfigureAwait(false);
        return config.Success ? null : $"docker compose config: {config.Tail(3)}";
    }

    /// <summary>
    /// The service's environment as compose resolves it (env_file and the compose file's environment:).
    /// The output contains secrets: it never goes through any log.
    /// </summary>
    public static async Task<(EnvSet? Environment, string? Error)> ResolvedEnvironmentAsync(DockerSlot slot, string service, CancellationToken ct = default)
    {
        var config = await RunRawAsync(slot, $"{Profile(slot)}config --format json", includeOverride: true, timeoutSeconds: 60, ct: ct).ConfigureAwait(false);
        if (!config.Success)
        {
            return (null, $"docker compose config: {Filter(slot, config.Tail(3))}");
        }

        try
        {
            using var json = JsonDocument.Parse(config.StandardOutput);
            if (!json.RootElement.TryGetProperty("services", out var services) || !services.TryGetProperty(service, out var definition))
            {
                return (null, $"the compose file has no service {service}");
            }

            var set = new EnvSet();
            if (definition.TryGetProperty("environment", out var environment) && environment.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in environment.EnumerateObject())
                {
                    var value = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? string.Empty : string.Empty;
                    set.Set(new EnvVariable(property.Name, value, EnvClass.Constant, "compose"));
                }
            }

            return (set, null);
        }
        catch (JsonException)
        {
            return (null, "docker compose config --format json: unreadable output");
        }
    }

    /// <summary>
    /// An existing project must carry this data folder's label on its first
    /// container: otherwise it belongs to another executable (or was created by hand) and is left alone. Error or null.
    /// </summary>
    public static async Task<string?> CheckLabelAsync(DockerSlot slot, CancellationToken ct = default)
    {
        var ps = await DockerCli.RunAsync($"ps -a --filter \"label=com.docker.compose.project={slot.Project}\" --format \"{{{{.ID}}}}\"", timeoutSeconds: 15, ct: ct).ConfigureAwait(false);
        if (!ps.Success)
        {
            return $"{DockerStatusReader.Unreachable}: {ps.Tail(1)}";
        }

        var first = ps.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).FirstOrDefault();
        if (first is null)
        {
            return null;
        }

        var label = await DockerCli.ContainerLabelAsync(first, DockerNames.LabelKey, ct).ConfigureAwait(false);
        return label == DockerNames.DataFolderTag
            ? null
            : $"project {slot.Project} exists but does not belong to this data folder (label {DockerNames.LabelKey} {(string.IsNullOrEmpty(label) ? "missing" : label)}): leaving it alone";
    }

    /// <summary>The override's text for the services compose resolves (see <see cref="WriteOverrideAsync"/>).</summary>
    public static string OverrideText(DockerSlot slot, IReadOnlyList<ComposeService> services)
    {
        var slotPorts = slot.Ports.ToLookup(
            p => p.Service,
            p => new ComposePort("127.0.0.1", p.Host.ToString(System.Globalization.CultureInfo.InvariantCulture), p.Container),
            StringComparer.Ordinal);

        // A fixed image name on a service that builds: every environment would build into the same one, and the
        // last build would decide whose code the others start. Who uses that image without building it follows.
        var builtImages = services
            .Where(s => s.HasBuild && s.Image is not null)
            .GroupBy(s => ImageKey(s.Image!), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal);
        var isWrittenForSlot = services.Any(s => s.Ports.Any(p => slotPorts[s.Name].Any(e => e.Published == p.Published)));

        var text = new StringBuilder("# Generated by Soffritto: data folder label on every service, slot isolation where the compose file needs it\nservices:\n");
        foreach (var service in services)
        {
            text.Append($"  {service.Name}:\n    labels:\n      {DockerNames.LabelKey}: \"{DockerNames.DataFolderTag}\"\n");
            if (isWrittenForSlot)
            {
                continue;
            }

            if (service.HasContainerName)
            {
                text.Append("    container_name: !reset null\n");
            }

            if (service.Image is { } image && builtImages.TryGetValue(ImageKey(image), out var builders))
            {
                text.Append($"    image: \"{SlotImage(slot, service.HasBuild ? service.Name : builders)}\"\n");
            }

            var expected = slotPorts[service.Name].ToList();
            if (!service.Ports.OrderBy(p => p.ToString()).SequenceEqual(expected.OrderBy(p => p.ToString())))
            {
                text.Append(expected.Count == 0
                    ? "    ports: !reset []\n"
                    : $"    ports: !override\n{string.Concat(expected.Select(p => $"      - \"{p}\"\n"))}");
            }
        }

        return text.ToString();
    }

    // The name compose itself gives to the image of a service that builds without naming it.
    private static string SlotImage(DockerSlot slot, string service) => $"{slot.Project}-{service}".ToLowerInvariant();

    // "name" and "name:latest" are the same image; a colon before a slash is a registry's port.
    private static string ImageKey(string image) => image.LastIndexOf(':') > image.LastIndexOf('/') ? image : $"{image}:latest";

    private static Task<ProcessOutcome> RunRawAsync(
        DockerSlot slot,
        string arguments,
        bool includeOverride,
        int timeoutSeconds,
        Action<string>? onOutputLine = null,
        CancellationToken ct = default)
    {
        var files = ComposeFileOptions(slot) + (includeOverride ? $" -f \"{slot.OverridePath}\"" : string.Empty);
        return DockerCli.RunAsync(
            $"compose -p {slot.Project} {files} --env-file \"{slot.SlotEnvPath}\" {arguments}",
            slot.ComposeFolder,
            timeoutSeconds,
            null,
            onOutputLine,
            ct);
    }

    private static string Profile(DockerSlot slot) => slot.HasContainerizedFrontend ? $"--profile {WebProfile} " : string.Empty;

    private static string Filter(DockerSlot slot, string text) => SecretFilter(slot)(text);

    // The values of the slot's env_files (constants and secrets) must never end up in a log: a
    // malformed env_file makes compose print the whole line.
    private static Func<string, string> SecretFilter(DockerSlot slot)
    {
        var values = new List<string>();
        try
        {
            if (Directory.Exists(slot.ComposeFolder))
            {
                foreach (var file in Directory.EnumerateFiles(slot.ComposeFolder, "*.env").Where(f => !string.Equals(Path.GetFileName(f), DockerSlot.SlotEnvFile, StringComparison.OrdinalIgnoreCase)))
                {
                    foreach (var line in File.ReadLines(file))
                    {
                        var equals = line.IndexOf('=');
                        if (equals > 0)
                        {
                            var value = line[(equals + 1)..].Trim().Trim('\'');
                            if (value.Length >= 6)
                            {
                                values.Add(value);
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        var ordered = values.Distinct(StringComparer.Ordinal).OrderByDescending(v => v.Length).ToList();
        return text => ordered.Aggregate(text, (current, value) => current.Replace(value, "***", StringComparison.Ordinal));
    }

    private static string Slash(string path) => path.Replace('\\', '/');

    // The slot.env prefix of a compose service: "my-api.v2" → MY_API_V2.
    private static string VariablePrefix(string service)
        => new string(service.Select(ch => char.IsAsciiLetterOrDigit(ch) ? char.ToUpperInvariant(ch) : '_').ToArray());

    private static bool NeedsQuotes(string value) => value.Any(ch => char.IsWhiteSpace(ch) || ch is '#' or '$' or '"' or '`');

    private static string DisplayFallback(string? folder) => string.IsNullOrWhiteSpace(folder) ? "(empty fallback)" : folder;
}

/// <summary>A published port as compose resolves it: host address (empty = every address), host port, container port.</summary>
public sealed record ComposePort(string HostIp, string Published, int Target)
{
    public override string ToString() => HostIp.Length > 0 ? $"{HostIp}:{Published}:{Target}" : $"{Published}:{Target}";
}

/// <summary>A service of the resolved compose file: name, whether it fixes container_name, published ports, image name (null if the file gives none) and whether it builds it.</summary>
public sealed record ComposeService(string Name, bool HasContainerName, IReadOnlyList<ComposePort> Ports, bool HasWatch = false, string? Image = null, bool HasBuild = false)
{
    /// <summary>The services of docker compose config --format json.</summary>
    public static List<ComposeService> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var result = new List<ComposeService>();
        if (!document.RootElement.TryGetProperty("services", out var services) || services.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var service in services.EnumerateObject())
        {
            var ports = new List<ComposePort>();
            if (service.Value.TryGetProperty("ports", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var port in list.EnumerateArray())
                {
                    var hostIp = port.TryGetProperty("host_ip", out var ip) ? ip.GetString() ?? string.Empty : string.Empty;
                    var published = port.TryGetProperty("published", out var p) ? p.ToString() : string.Empty;
                    var target = port.TryGetProperty("target", out var t) && t.TryGetInt32(out var number) ? number : 0;
                    ports.Add(new ComposePort(hostIp, published, target));
                }
            }

            var hasName = service.Value.TryGetProperty("container_name", out var name) && name.ValueKind == JsonValueKind.String && name.GetString()?.Length > 0;
            var hasWatch = service.Value.TryGetProperty("develop", out var develop) && develop.ValueKind == JsonValueKind.Object && develop.TryGetProperty("watch", out _);
            var image = service.Value.TryGetProperty("image", out var i) && i.ValueKind == JsonValueKind.String && i.GetString() is { Length: > 0 } text ? text : null;
            var hasBuild = service.Value.TryGetProperty("build", out var build) && build.ValueKind == JsonValueKind.Object;
            result.Add(new ComposeService(service.Name, hasName, ports, hasWatch, image, hasBuild));
        }

        return result;
    }
}
