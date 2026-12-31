using Soffritto.Core.Configuration;
using Soffritto.Core.Docker;

namespace Soffritto.Core.Env;

/// <summary>
/// The files Docker environments need and git does not have (secrets, local configuration), in
/// &lt;root&gt;\SoffrittoData\private-files\&lt;repository id&gt; at the same path as in the repository.
/// A person puts them there: Docker environments read nothing from the local clones, which keep their own.
/// </summary>
public static class PrivateFiles
{
    private const string LockName = "private-files.lock";

    /// <summary>The entry's folder; a part has its own path inside its owner's, as in the repository.</summary>
    public static string FolderOf(AppConfiguration c, RepositoryConfiguration repository)
        => Path.Combine(DockerDefaults.PrivateFilesFolder(c.Root), c.CloneEntryOf(repository).Id, repository.PartPath ?? string.Empty);

    /// <summary>The file with the repository's constants, relative to it: the constants source or the env file; null without one.</summary>
    public static string? EnvFileOf(RepositoryConfiguration repository)
        => repository.Env is { Adapter: not EnvAdapterKind.Manual } env && (env.ConstantsSource.Length > 0 ? env.ConstantsSource : env.Target) is { Length: > 0 } file ? file : null;

    /// <summary>The secrets file: absolute, or in the entry's folder; null without secrets.</summary>
    public static string? SecretsPathOf(AppConfiguration c, RepositoryConfiguration repository)
        => repository.Env?.Secrets is { Source.Length: > 0 } secrets
            ? Path.IsPathFullyQualified(secrets.Source) ? secrets.Source : Path.Combine(FolderOf(c, repository), secrets.Source)
            : null;

    /// <summary>A file of the entry as git names it, relative to the root of the clone.</summary>
    public static string InClone(RepositoryConfiguration repository, string file)
        => Path.Combine(repository.PartPath ?? string.Empty, file).Replace('\\', '/');

    /// <summary>
    /// The files the entry's configuration names that neither git nor its folder has: the secrets, the env
    /// file and the declared ones. Files nobody declared cannot be told missing.
    /// </summary>
    /// <param name="clone">The worktree or the source clone to look into, at <paramref name="reference"/>.</param>
    public static async Task<IReadOnlyList<string>> MissingAsync(AppConfiguration c, RepositoryConfiguration repository, string clone, string reference, CancellationToken ct = default)
    {
        var missing = new List<string>();
        if (SecretsPathOf(c, repository) is { } secrets && !File.Exists(secrets))
        {
            missing.Add(repository.Env!.Secrets!.Source);
        }

        var folder = FolderOf(c, repository);
        var others = (repository.Docker?.LocalFiles ?? [])
            .Prepend(EnvFileOf(repository))
            .OfType<string>()
            .Where(f => !File.Exists(Path.Combine(folder, f)))
            .ToList();
        if (others.Count > 0 && await SourceCloneRepository.TrackedFilesAsync(clone, reference, ct).ConfigureAwait(false) is { } tracked)
        {
            missing.AddRange(others.Where(f => !tracked.Contains(InClone(repository, f))));
        }

        return missing;
    }

    /// <summary><see cref="MissingAsync(AppConfiguration, RepositoryConfiguration, string, string, CancellationToken)"/> on the development branch of the source clone; empty without a source clone.</summary>
    public static async Task<IReadOnlyList<string>> MissingAsync(AppConfiguration c, RepositoryConfiguration repository, CancellationToken ct = default)
        => c.CloneEntryOf(repository) is { SourceClone: { Length: > 0 } bare } clone && SourceCloneRepository.IsBare(bare)
            ? await MissingAsync(c, repository, bare, GitConventions.RemoteReference(clone.DevBranch), ct).ConfigureAwait(false)
            : [];

    /// <summary>What to do about the files <see cref="MissingAsync(AppConfiguration, RepositoryConfiguration, CancellationToken)"/> found, in one sentence; null if there are none.</summary>
    public static string? Warning(AppConfiguration c, RepositoryConfiguration repository, IReadOnlyList<string> missing)
        => missing.Count == 0
            ? null
            : $"{repository.Id} needs {string.Join(", ", missing)}, which git does not have: put {(missing.Count == 1 ? "it" : "them")} in {FolderOf(c, repository)}";

    /// <summary>
    /// The files to copy into the worktree as they are, relative to the entry: everything in its folder except
    /// the env and secrets files of the entries in the same clone, which <see cref="EnvResolver"/> reads.
    /// </summary>
    public static IReadOnlyList<string> ToCopy(AppConfiguration c, RepositoryConfiguration repository)
    {
        var folder = FolderOf(c, repository);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var owner = c.CloneEntryOf(repository);
        var read = c.PartsOf(owner)
            .Prepend(owner)
            .SelectMany(r => new[] { EnvFileOf(r) is { } file ? Path.Combine(FolderOf(c, r), file) : null, SecretsPathOf(c, r), r.Env is { Target.Length: > 0 } env ? Path.Combine(FolderOf(c, r), env.Target) : null })
            .OfType<string>()
            .Select(Path.GetFullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => !read.Contains(Path.GetFullPath(f)))
            .Select(f => Path.GetRelativePath(folder, f))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Once per machine, on the first run of a version with these folders: until then Docker environments read
    /// those files from a local environment, and now they are copied from there. The folder itself says it is
    /// done, so afterwards nothing is copied any more. Without source clones there is nothing to bring along.
    /// Error or null; after an error the next call starts again.
    /// </summary>
    public static async Task<string?> AdoptAsync(AppConfiguration c, Action<string>? log = null, CancellationToken ct = default)
    {
        var folder = DockerDefaults.PrivateFilesFolder(c.Root);
        if (Directory.Exists(folder) || !Path.IsPathFullyQualified(c.Root) || !Directory.Exists(c.Root)
            || !c.Repositories.Any(r => r.SourceClone is { Length: > 0 } bare && SourceCloneRepository.IsBare(bare)))
        {
            return null;
        }

        var temporary = folder + ".tmp";
        try
        {
            using var held = await CrossProcessLock.AcquireAsync(Path.Combine(ConfigurationFiles.DataFolder, LockName), TimeSpan.FromMinutes(1), ct).ConfigureAwait(false);
            if (Directory.Exists(folder))
            {
                return null;
            }

            if (Directory.Exists(temporary))
            {
                Directory.Delete(temporary, recursive: true);
            }

            Directory.CreateDirectory(temporary);
            var source = c.TemplateNumber() is { } number ? c.Environment(number) : null;
            foreach (var repository in c.Repositories.Where(r => c.CloneEntryOf(r).SourceClone is { Length: > 0 } bare && SourceCloneRepository.IsBare(bare)))
            {
                var destination = Path.Combine(temporary, Path.GetRelativePath(folder, FolderOf(c, repository)));
                Directory.CreateDirectory(destination);
                if (source is not null && c.RepositoriesOf(source).FirstOrDefault(r => ReferenceEquals(r.Repository, repository)) is { } entry && Directory.Exists(entry.Path))
                {
                    foreach (var file in await CopyAsync(entry, destination, ct).ConfigureAwait(false))
                    {
                        log?.Invoke($"{repository.Id}: {file} copied from environment {source.Number} to {FolderOf(c, repository)}");
                    }
                }
            }

            Directory.Move(temporary, folder);
            log?.Invoke($"Docker environments now read the files git does not have from {folder}, no longer from the local clones");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or System.Text.Json.JsonException)
        {
            return $"the files git does not have were not copied to {folder}: {ex.Message}";
        }
    }

    /// <summary>
    /// Creates the entry's folder, for a person to fill. <see cref="AdoptAsync"/> comes first, because the
    /// first folder tells it there is nothing left to bring along. Error or null.
    /// </summary>
    public static async Task<string?> CreateFolderAsync(AppConfiguration c, RepositoryConfiguration repository, Action<string>? log = null, CancellationToken ct = default)
    {
        if (await AdoptAsync(c, log, ct).ConfigureAwait(false) is { } adoptError)
        {
            return adoptError;
        }

        try
        {
            Directory.CreateDirectory(FolderOf(c, repository));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"{FolderOf(c, repository)} not created: {ex.Message}";
        }
    }

    private static async Task<IReadOnlyList<string>> CopyAsync(EnvironmentRepository entry, string destination, CancellationToken ct)
    {
        var copied = new List<string>();
        var repository = entry.Repository;
        if (EnvFileOf(repository) is { } envFile && File.Exists(Path.Combine(entry.Path, envFile)))
        {
            if (await CommittedAsync(envFile).ConfigureAwait(false) is not { } committed)
            {
                Copy(envFile);
            }
            else
            {
                // Only what was changed by hand: a whole copy would hide every later change of the branch.
                var adapter = EnvAdapters.For(repository.Env!.Adapter);
                var before = adapter.Parse(committed, envFile);
                var changed = new EnvSet(adapter.Read(Path.Combine(entry.Path, envFile)).Where(v => before[v.Name]?.Value != v.Value));
                if (changed.Count > 0)
                {
                    adapter.Write(Path.Combine(destination, envFile), changed, new EnvWriteOptions());
                    copied.Add($"{changed.Count} changed values of {envFile}");
                }
            }
        }

        if (repository.Env?.Secrets is { Source.Length: > 0 } secrets && !Path.IsPathFullyQualified(secrets.Source) && File.Exists(Path.Combine(entry.Path, secrets.Source)))
        {
            Copy(secrets.Source);
        }

        foreach (var file in (repository.Docker?.LocalFiles ?? []).Where(f => File.Exists(Path.Combine(entry.Path, f))))
        {
            if (await CommittedAsync(file).ConfigureAwait(false) is not { } committed || !SameText(committed, File.ReadAllText(Path.Combine(entry.Path, file))))
            {
                Copy(file);
            }
        }

        return copied;

        Task<string?> CommittedAsync(string file) => SourceCloneRepository.ReadFileAsync(entry.ClonePath, "HEAD", InClone(repository, file), ct);

        void Copy(string file)
        {
            var target = Path.Combine(destination, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(entry.Path, file), target, overwrite: true);
            copied.Add(file);
        }
    }

    // git gives the text with its own line endings, the clone with those of the checkout.
    private static bool SameText(string a, string b) => Normalized(a) == Normalized(b);

    private static string Normalized(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimStart('\uFEFF').TrimEnd('\n');
}
