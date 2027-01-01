using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;
using Soffritto.Core.AzureDevOps;
using Soffritto.Core.Docker;
using Soffritto.Core.Env;

namespace Soffritto.Core.Configuration;

/// <summary>A value an import changes, by its path in the file.</summary>
/// <param name="Before">Null for something added.</param>
/// <param name="After">Null for something removed.</param>
public sealed record ConfigurationChange(string What, JsonNode? Before, JsonNode? After);

/// <summary>What importing a file would do to config.json.</summary>
/// <param name="Errors">Why it cannot be imported; with any of these there is nothing to confirm.</param>
/// <param name="MissingFolders">Clones and source clones the result names that are not on disk: the setup's Save creates them.</param>
/// <param name="Code">The hash of this plan, to confirm it; empty with errors or nothing to change.</param>
public sealed record ImportPlan(
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<ConfigurationChange> Changes,
    IReadOnlyList<string> MissingFolders,
    string Code);

/// <summary>
/// Importing a configuration file from outside the app, with the rules of the setup's “Import json…” and Save:
/// the file decides catalog, local environments and settings, while what exists on this machine stays (Docker
/// environments, pool tunnels, the PAT). A plan first, then the write of that same plan.
/// </summary>
public static class ConfigurationImport
{
    private const string Hidden = "(hidden)";

    private static readonly JsonSerializerOptions Strict = new(ConfigurationFiles.Json) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    /// <summary>The configuration an import replaced; the same file as the import at the app's startup.</summary>
    public static string BackupPath => Path.Combine(ConfigurationFiles.DataFolder, "config.prima-import.json");

    /// <summary>The configuration as JSON without the PAT, for whoever must not see it.</summary>
    public static JsonNode WithoutSecrets(AppConfiguration configuration) => Masked(configuration, configuration.AzureDevOps.PatProtected);

    public static ImportPlan Plan(string path)
    {
        var current = ConfigurationFiles.TryLoad(out var currentError);
        return currentError is not null
            ? Refused($"config.json cannot be read, so the import would lose it: {currentError}. Fix it from the setup first.")
            : Read(path, out var error) is { } imported ? PlanOf(current, imported, UnknownKeys(path)).Plan : Refused(error!);
    }

    /// <summary>
    /// Writes the plan with that <paramref name="code"/>, keeping a copy of the previous file in <see cref="BackupPath"/>.
    /// If the file or config.json changed since, nothing is written and the plan is the new one.
    /// </summary>
    public static async Task<(ImportPlan Plan, string? Error)> ApplyAsync(string path, string code, CancellationToken ct = default)
    {
        var plan = Plan(path);
        if (plan.Errors.Count > 0)
        {
            return (plan, "the file cannot be imported as it is");
        }

        if (plan.Code.Length == 0)
        {
            return (plan, null);
        }

        if (!string.Equals(plan.Code, code, StringComparison.OrdinalIgnoreCase))
        {
            return (plan, "the confirmation code is not the one of the current plan (the file or config.json changed since it was shown, or the code is wrong)");
        }

        if (RedirectedFolder() is { } redirected)
        {
            return (plan, RedirectedMessage(redirected));
        }

        // The one-time copy of the private files reads them from an environment this import may remove.
        if (ConfigurationFiles.TryLoad(out _) is { } before && await PrivateFiles.AdoptAsync(before, ct: ct).ConfigureAwait(false) is { } adoptError)
        {
            return (plan, adoptError);
        }

        if (Read(path, out var readError) is not { } imported)
        {
            return (plan, readError);
        }

        var error = ConfigurationFiles.Update(
            file =>
            {
                var exists = File.Exists(ConfigurationFiles.ConfigPath);
                var (now, result) = PlanOf(exists ? file : null, imported, []);
                if (now.Code != plan.Code)
                {
                    return "config.json changed while the import was starting: check the file again";
                }

                if (!string.IsNullOrEmpty(result.AzureDevOps.Pat))
                {
                    result.AzureDevOps.PatProtected = AzureDevOpsSecrets.Protect(result.AzureDevOps.Pat);
                }

                result.AzureDevOps.Pat = null;
                if (exists)
                {
                    File.Copy(ConfigurationFiles.ConfigPath, BackupPath, overwrite: true);
                }

                file.Root = result.Root;
                file.Repositories = result.Repositories;
                file.Environments = result.Environments;
                file.AzureDevOps = result.AzureDevOps;
                file.Docker = result.Docker;
                file.TunnelPool = result.TunnelPool;
                return null;
            },
            File.Exists(ConfigurationFiles.ConfigPath) ? ConfigurationFileFallback.Refuse : ConfigurationFileFallback.Replace);
        return (plan, error);
    }

    /// <summary>
    /// Where Windows really writes the data folder's new files when this process runs inside a packaged app
    /// (MSIX): a private copy that Soffritto, started on its own, never reads. Null when they go where they should.
    /// </summary>
    public static string? RedirectedFolder()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var folder = ConfigurationFiles.DataFolder;
        while (!Directory.Exists(folder))
        {
            if (Path.GetDirectoryName(folder) is not { } parent)
            {
                return null;
            }

            folder = parent;
        }

        try
        {
            using var probe = new FileStream(Path.Combine(folder, $"soffritto-{Guid.NewGuid():N}.tmp"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Delete, 1, FileOptions.DeleteOnClose);
            var buffer = new char[32768];
            var length = GetFinalPathNameByHandle(probe.SafeFileHandle, buffer, (uint)buffer.Length, 0);
            var real = length > 0 && length < buffer.Length ? new string(buffer, 0, (int)length) : string.Empty;
            return real.Contains(@"\Packages\", StringComparison.OrdinalIgnoreCase) && real.Contains(@"\LocalCache\", StringComparison.OrdinalIgnoreCase)
                && !folder.Contains(@"\LocalCache\", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(real.StartsWith(@"\\?\", StringComparison.Ordinal) ? real[4..] : real)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string RedirectedMessage(string folder)
        => $"this server was started by a packaged app, and Windows would write config.json to that app's private copy ({folder}), which Soffritto does not read: "
            + "a person imports the file from the app, with “Import json…” and Save in the setup, or this server must be started by a client outside that app";

    private static ImportPlan Refused(string error) => new([error], [], [], [], string.Empty);

    private static AppConfiguration? Read(string path, out string? error)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            error = $"'{path}' is not a full path";
            return null;
        }

        var configuration = ConfigurationFiles.TryRead(path, out error);
        if (configuration is null)
        {
            error ??= $"{path} does not exist";
        }

        return configuration;
    }

    // Reading skips a key it does not know: a mistyped one would look imported and do nothing.
    private static IReadOnlyList<string> UnknownKeys(string path)
    {
        try
        {
            JsonSerializer.Deserialize<AppConfiguration>(File.ReadAllText(path), Strict);
            return [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return [$"The file has a key this version does not know and ignores (the first one found): {ex.Message}"];
        }
    }

    private static (ImportPlan Plan, AppConfiguration Result) PlanOf(AppConfiguration? current, AppConfiguration imported, IReadOnlyList<string> notes)
    {
        var warnings = notes.ToList();
        var result = Compose(current, imported, warnings);
        var errors = result.Validate().ToList();
        if (errors.Count == 0 && current is not null)
        {
            errors.AddRange(ProtectionsLost(current, result));
            errors.AddRange(DockerEnvironmentsMoved(current, result));
        }

        if (errors.Count > 0)
        {
            return (new ImportPlan(errors, warnings, [], [], string.Empty), result);
        }

        var changes = Compare(current, result);
        warnings.AddRange(result.Warnings());
        return (new ImportPlan([], warnings, changes, MissingFolders(result), changes.Count == 0 ? string.Empty : CodeOf(current, result)), result);
    }

    private static AppConfiguration Compose(AppConfiguration? current, AppConfiguration imported, List<string> warnings)
    {
        var result = ConfigurationFiles.Copy(imported);

        var left = result.DockerEnvironments.Where(e => current?.Environment(e.Number) is not { Kind: EnvironmentKind.Docker }).Select(e => e.Number).ToList();
        if (left.Count > 0)
        {
            warnings.Add($"The file's Docker environments {string.Join(", ", left)} are left out: their worktrees and containers are not on this machine.");
        }

        result.Environments = [.. result.LocalEnvironments.Concat(current?.DockerEnvironments ?? []).OrderBy(e => e.Number)];
        KeepPat(current?.AzureDevOps ?? new AzureDevOpsConfiguration(), result.AzureDevOps, warnings);

        if (current is null)
        {
            return result;
        }

        if (result.TunnelPool.Tunnels.Where(t => current.TunnelPool.Tunnels.All(c => c.Description != t.Description)).Select(t => t.Description).ToList() is { Count: > 0 } tunnels)
        {
            warnings.Add($"The file's pool tunnels {string.Join(", ", tunnels)} are left out: a tunnel is added from the setup's “Tunnels” tab.");
        }

        result.TunnelPool.Tunnels = [.. current.TunnelPool.Tunnels.Select(t => new PoolTunnelConfiguration
        {
            Description = t.Description,
            Label = result.TunnelPool.Tunnels.FirstOrDefault(i => i.Description == t.Description)?.Label ?? t.Label,
        })];

        if (!string.Equals(current.Root, result.Root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(DockerDefaults.PrivateFilesFolder(current.Root)))
        {
            warnings.Add($"The clones folder changes: the private files of the Docker environments stay in {DockerDefaults.PrivateFilesFolder(current.Root)}, and new environments look for them in {DockerDefaults.PrivateFilesFolder(result.Root)}.");
        }

        return result;
    }

    // The saved PAT belongs to the server it was entered for: an import that changes the address must not send it there.
    private static void KeepPat(AzureDevOpsConfiguration current, AzureDevOpsConfiguration result, List<string> warnings)
    {
        if (!string.IsNullOrEmpty(result.Pat))
        {
            return;
        }

        // One encrypted by another user or machine is as good as none.
        if (result.PatProtected == current.PatProtected || AzureDevOpsSecrets.PatOf(result) is null)
        {
            var sameServer = string.Equals(current.CollectionUrl.TrimEnd('/'), result.CollectionUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
            result.PatProtected = sameServer ? current.PatProtected : null;
        }

        if (result is { IsConfigured: true, Authentication: AzureAuthentication.Pat } && AzureDevOpsSecrets.PatOf(result) is null)
        {
            warnings.Add("Azure DevOps will have no usable PAT: enter it in the setup's “DevOps” tab.");
        }
    }

    private static IEnumerable<string> ProtectionsLost(AppConfiguration current, AppConfiguration result)
        => current.LocalEnvironments
            .Where(e => e.ProtectedDatabase && result.Environment(e.Number) is not { ProtectedDatabase: true })
            .Select(e => $"Environment {e.Number} has a protected database and the file removes the environment or its protection: only a person does it, from the setup.");

    // The same fields the setup locks: they name folders, ports and databases already in use.
    private static IEnumerable<string> DockerEnvironmentsMoved(AppConfiguration current, AppConfiguration result)
    {
        foreach (var environment in current.DockerEnvironments)
        {
            var before = InUse(current, environment);
            var after = InUse(result, environment);
            if (before.Keys.Where(k => before[k] != after[k]).ToList() is { Count: > 0 } moved)
            {
                yield return $"Docker environment {environment.Number} uses values the file changes ({string.Join(", ", moved)}): leave them as they are, or destroy the environment first with “Destroy” in the app.";
            }
        }
    }

    private static Dictionary<string, string> InUse(AppConfiguration c, EnvironmentDefinition environment)
    {
        var slot = DockerSlot.Of(c, environment);
        var repositories = c.RepositoriesOf(environment);
        return new()
        {
            ["folders"] = Text(repositories.Select(r => $"{r.Id} {r.Path}")),
            ["source clones"] = Text(repositories.Select(r => $"{r.Id} {c.CloneEntryOf(r.Repository).SourceClone}")),
            ["compose services"] = Text(repositories.Select(r => $"{r.Id} {slot.ServiceOf(r)}")),
            ["compose files"] = Text(slot.ComposeOwner is null ? [] : ComposeRunner.ComposePaths(slot)),
            ["published ports"] = Text(slot.Ports.Select(p => p.ToString())),
            ["database"] = $"{slot.HasDatabase} {slot.DatabasePort} {slot.Database}",
        };

        static string Text(IEnumerable<string> lines) => string.Join("\n", lines);
    }

    private static List<string> MissingFolders(AppConfiguration c)
        => [.. c.LocalEnvironments
            .SelectMany(c.RepositoriesOf)
            .Select(r => r.ClonePath)
            .Concat(c.Repositories.Select(r => r.SourceClone).OfType<string>().Where(s => s.Length > 0))
            .Where(f => !Directory.Exists(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    private static List<ConfigurationChange> Compare(AppConfiguration? current, AppConfiguration result)
    {
        var changes = new List<ConfigurationChange>();
        Compare(string.Empty, current is null ? new JsonObject() : Keyed(Masked(current, current.AzureDevOps.PatProtected)), Keyed(Masked(result, current?.AzureDevOps.PatProtected)), changes);

        // The catalog's order is the order of the cards, and the first of a type is the primary one.
        var before = (current?.Repositories ?? []).Select(r => r.Id).Where(id => result.Repository(id) is not null).ToList();
        var after = result.Repositories.Select(r => r.Id).Where(id => current?.Repository(id) is not null).ToList();
        if (!before.SequenceEqual(after, StringComparer.OrdinalIgnoreCase))
        {
            changes.Add(new ConfigurationChange("order of repositories", JsonSerializer.SerializeToNode(before), JsonSerializer.SerializeToNode(after)));
        }

        return changes;
    }

    private static void Compare(string path, JsonNode? before, JsonNode? after, List<ConfigurationChange> changes)
    {
        if (JsonNode.DeepEquals(before, after))
        {
            return;
        }

        if (before is JsonObject from && after is JsonObject to)
        {
            foreach (var key in from.Select(p => p.Key).Union(to.Select(p => p.Key)).ToList())
            {
                Compare(path.Length == 0 ? key : $"{path}.{key}", from[key], to[key], changes);
            }

            return;
        }

        changes.Add(new ConfigurationChange(path, before?.DeepClone(), after?.DeepClone()));
    }

    // Repositories by id and environments by number: an entry added in the middle is one change, not a shift of them all.
    private static JsonNode Keyed(JsonNode configuration)
    {
        foreach (var (list, key) in new[] { ("repositories", "id"), ("environments", "number") })
        {
            var entries = new JsonObject();
            foreach (var entry in configuration[list]?.AsArray() ?? [])
            {
                entries[entry![key]!.ToString()] = entry.DeepClone();
            }

            configuration[list] = entries;
        }

        return configuration;
    }

    private static JsonNode Masked(AppConfiguration configuration, string? knownPat)
    {
        var node = JsonNode.Parse(ConfigurationFiles.Serialize(configuration))!;
        if (node["azureDevOps"] is JsonObject azure && (azure.ContainsKey("pat") || azure.ContainsKey("patProtected")))
        {
            var isKnown = string.IsNullOrEmpty(configuration.AzureDevOps.Pat) && configuration.AzureDevOps.PatProtected == knownPat;
            azure.Remove("pat");
            azure["patProtected"] = isKnown ? Hidden : $"new value {Hidden}";
        }

        return node;
    }

    private static string CodeOf(AppConfiguration? current, AppConfiguration result)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{(current is null ? string.Empty : ConfigurationFiles.Serialize(current))}\n{ConfigurationFiles.Serialize(result)}")))[..12].ToLowerInvariant();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);
}
