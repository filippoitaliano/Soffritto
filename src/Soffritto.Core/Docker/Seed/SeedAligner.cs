using System.Text.RegularExpressions;
using Soffritto.Core.Configuration;
using Soffritto.Core.Env;

namespace Soffritto.Core.Docker.Seed;

/// <summary>
/// "Align seed": restores the configured seed into a temporary container, applies the development branch's
/// migrations from the seed worktree, shrinks it and saves it as a new file next to the
/// configured one, with the date in its name; seed.path moves to the new file, the previous one stays.
/// </summary>
public static partial class SeedAligner
{
    [GeneratedRegex(@"-\d{8}-\d{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex DateSuffix();

    /// <summary>
    /// &lt;seed folder&gt;\&lt;base name&gt;-&lt;yyyyMMdd-HHmmss&gt;.bak, with the base name stripped of its
    /// extension and of any existing date suffix.
    /// </summary>
    public static string TargetPathOf(string seedPath, DateTime now, string extension = ".bak")
    {
        var name = DateSuffix().Replace(Path.GetFileNameWithoutExtension(seedPath), string.Empty);
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(seedPath))!, $"{name}-{now:yyyyMMdd-HHmmss}{extension}");
    }

    /// <summary>
    /// Aligns the seed of <paramref name="backendId"/> to its development branch and calls <paramref name="onNewSeedPath"/> with the new file after
    /// writing it to seed.path. A failed migration leaves the seed as it is. Error or null.
    /// </summary>
    public static async Task<string?> AlignAsync(AppConfiguration c, string backendId, Action<string> onNewSeedPath, Action<string> log, CancellationToken ct = default)
    {
        if (c.SeedBackend(backendId) is not { Seed: { } seed } backend)
        {
            return $"{backendId} has no seed configured";
        }

        var clone = c.CloneEntryOf(backend);
        if (clone.SourceClone is not { Length: > 0 } bare || !SourceCloneRepository.IsBare(bare))
        {
            return $"{backend.Id} has no source clone: \"Align seed\" applies the migrations of its development branch";
        }

        var (seedLock, lockError) = SeedLock.Acquire();
        if (seedLock is null)
        {
            return lockError;
        }

        var provider = SeedProviders.For(seed.Kind);
        var started = false;
        try
        {
            if (await SourceCloneRepository.FetchAsync(bare, log, ct).ConfigureAwait(false) is { } fetchError)
            {
                return fetchError;
            }

            var slot = DockerSlot.Seed(c, backend);
            var entry = slot.Backend!;
            if (await PrepareWorktreeAsync(bare, entry.ClonePath, clone.RemoteDevBranch, log, ct).ConfigureAwait(false) is { } worktreeError)
            {
                return worktreeError;
            }

            // The seed worktree points to the temporary container: the same connection goes to
            // --connection and to ConnectionStrings__<name> of the dotnet ef process.
            var target = entry.Repository.Env is { Target.Length: > 0 } env ? Path.Combine(entry.Path, env.Target) : null;
            if (await PrivateFiles.AdoptAsync(c, log, ct).ConfigureAwait(false) is { } adoptError)
            {
                return adoptError;
            }

            var resolution = await EnvResolver.ResolveAsync(c, entry, slot, poolUrls: null, targetIsNew: target is null || !File.Exists(target), ct: ct).ConfigureAwait(false);
            foreach (var line in await EnvResolver.WriteLocalAsync(c, entry, resolution, ct).ConfigureAwait(false))
            {
                log(line);
            }

            // Without a seed file the alignment builds the first one: empty database plus every migration.
            string? bak = null;
            if (seed.Path.Length > 0)
            {
                (bak, var prepareError) = await SeedArchive.PrepareAsync(seed.Path, log, ct).ConfigureAwait(false);
                if (bak is null)
                {
                    return prepareError;
                }
            }

            started = true;
            if (await provider.StartTemporaryAsync(seed, slot.DatabasePort, log, ct).ConfigureAwait(false) is { } startError)
            {
                return startError;
            }

            if (await provider.WaitReadyAsync(slot.HostConnectionString, ct: ct).ConfigureAwait(false) is { } readyError)
            {
                return readyError;
            }

            var loaded = bak is null
                ? await provider.CreateEmptyAsync(DockerNames.SeedContainer, slot.HostConnectionString, slot.DatabaseName, log, ct).ConfigureAwait(false)
                : await provider.RestoreAsync(DockerNames.SeedContainer, bak, slot.HostConnectionString, slot.DatabaseName, log, ct).ConfigureAwait(false);
            if (loaded is { } restoreError)
            {
                return restoreError;
            }

            var probe = AppConfiguration.ToProbeOptions(backend);
            foreach (var startup in probe.Contexts.Select(x => x.RelativeStartupProjectPath).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                // On a freshly created or moved worktree dotnet ef fails without project.assets.json (NETSDK1004).
                var restore = await ProcessRunner.RunAsync("dotnet", $"restore \"{Path.Combine(entry.Path, startup)}\"", entry.Path, 600, cancellationToken: ct).ConfigureAwait(false);
                if (!restore.Success)
                {
                    return $"dotnet restore of {startup}: {restore.BuildError(3)}";
                }
            }

            foreach (var context in probe.Contexts)
            {
                if (DatabaseGuard.Check(entry.Path, probe, slot.DatabasePort, slot.DatabaseName) is { } guard)
                {
                    return guard;
                }

                log($"{context.Name} migrations from {clone.RemoteDevBranch}");
                var update = await MigrationApplier.UpdateDatabaseAsync(entry.Path, context, null, log, ct, slot.HostConnectionString, backend.ConnectionStringName).ConfigureAwait(false);
                if (!update.Success)
                {
                    return $"{context.Name} migrations not applied, the seed stays as it is: {await MigrationApplier.FailureReasonAsync(entry.Path, context, update, ct).ConfigureAwait(false)}";
                }
            }

            var history = await provider.ReadAppliedMigrationsAsync(slot.HostConnectionString, ct).ConfigureAwait(false);
            if (history.Error is not null)
            {
                return $"history of the aligned seed: {history.Error}";
            }

            var (dev, devError) = await SeedMigrations.DevMigrationsAsync(c, backend, ct).ConfigureAwait(false);
            if (dev is null)
            {
                return devError;
            }

            var extension = seed.Kind == SeedKind.PostgreSql ? ".dump" : ".bak";
            var newSeed = TargetPathOf(
                seed.Path.Length > 0 ? seed.Path : Path.Combine(DockerDefaults.SeedsFolder(c.Root), $"{slot.DatabaseName}{extension}"),
                DateTime.Now,
                extension);
            Directory.CreateDirectory(Path.GetDirectoryName(newSeed)!);
            if (await provider.BackupAsync(DockerNames.SeedContainer, slot.HostConnectionString, slot.DatabaseName, newSeed, log, ct).ConfigureAwait(false) is { } backupError)
            {
                return backupError;
            }

            var applied = history.Applied.Select(a => a.MigrationId).ToHashSet(StringComparer.Ordinal);
            var allKnown = dev.Values.SelectMany(ids => ids).ToHashSet(StringComparer.Ordinal);
            var last = dev
                .Select(p => (p.Key, Last: p.Value.Where(applied.Contains).Order(StringComparer.Ordinal).LastOrDefault()))
                .Where(p => p.Last is not null)
                .ToDictionary(p => p.Key, p => p.Last!, StringComparer.Ordinal);
            var unknown = applied.Where(id => !allKnown.Contains(id)).Order(StringComparer.Ordinal).ToList();
            var devCommit = await SourceCloneRepository.RevParseAsync(bare, GitConventions.RemoteReference(clone.DevBranch), ct).ConfigureAwait(false);
            SeedInfo.Write(new SeedInfo(newSeed, await SeedInfo.HashAsync(newSeed, ct).ConfigureAwait(false), DateTimeOffset.Now, clone.RemoteDevBranch, devCommit, last, unknown));

            var pathError = ConfigurationFiles.Update(
                configuration =>
                {
                    if (configuration.Repositories.FirstOrDefault(r => string.Equals(r.Id, backendId, StringComparison.OrdinalIgnoreCase)) is not BackendConfiguration { Seed: { } saved })
                    {
                        return $"{backendId} no longer has a seed in config.json";
                    }

                    saved.Path = newSeed;
                    return null;
                },
                ConfigurationFileFallback.Refuse);
            if (pathError is not null)
            {
                return $"new seed written to {newSeed}, but seed.path was not updated: {pathError}";
            }

            log($"seed.path is now {newSeed}; the previous {seed.Path} is kept");
            onNewSeedPath(newSeed);
            return null;
        }
        finally
        {
            if (started && await provider.StopTemporaryAsync(log, CancellationToken.None).ConfigureAwait(false) is { } stopError)
            {
                log(stopError);
            }

            seedLock.Dispose();
        }
    }

    // The seed worktree, detached on the development branch: created if missing, stopped if it has changes.
    private static async Task<string?> PrepareWorktreeAsync(string bare, string worktree, string dev, Action<string> log, CancellationToken ct)
    {
        if (!GitDirectory.Exists(worktree))
        {
            var add = await SourceCloneRepository.AddDetachedWorktreeAsync(bare, worktree, dev, log, ct).ConfigureAwait(false);
            return add.Success ? null : $"seed worktree not created: {add.GitError()}";
        }

        // The previous alignment left its env file here: git reports it as a change when the file is versioned.
        if (await WorktreeWrites.RestoreAsync(worktree, log, ct).ConfigureAwait(false) is { } restoreError)
        {
            return $"seed worktree: {restoreError}";
        }

        var status = await GitStatusReader.ReadAsync(worktree, fetch: false, ct).ConfigureAwait(false);
        if (status.Error is not null)
        {
            return $"seed worktree {worktree}: {status.Error}";
        }

        if (status.DirtyFiles > 0 || GitStatusReader.ReadOperationInProgress(worktree) is not null)
        {
            return $"the seed worktree {worktree} has changes or an unfinished git operation: fix it before aligning";
        }

        var checkout = await SourceCloneRepository.CheckoutDetachedAsync(worktree, dev, log, ct).ConfigureAwait(false);
        return checkout.Success ? null : $"seed worktree not moved to {dev}: {checkout.GitError()}";
    }
}
