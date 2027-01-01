using System.Security.Cryptography;

namespace Soffritto.Core.Docker;

/// <summary>
/// The files Soffritto writes in a worktree and git may report as changes, like a versioned env file.
/// The hash of what it wrote stays in the worktree's own git folder, which git deletes with the
/// worktree. A file that still has that content is not work to lose; one edited by a person, before or
/// after Soffritto wrote it, is.
/// </summary>
public static class WorktreeWrites
{
    private const string RecordName = "soffritto-writes";

    private const string Modified = " M";

    /// <summary>Runs <paramref name="write"/> on a file of the worktree and records the result; outside a worktree it only writes.</summary>
    public static async Task RunAsync(string worktree, string path, Action write, CancellationToken ct = default)
    {
        if (!GitDirectory.IsWorktree(worktree))
        {
            write();
            return;
        }

        var file = Relative(worktree, path);
        var record = Read(worktree);

        // Someone's uncommitted changes survive the write, mixed with Soffritto's: such a file is never recorded.
        var onlyOurs = !File.Exists(path)
            || IsAsWritten(worktree, file, record)
            || await SourceCloneRepository.FileStatusAsync(worktree, file, ct).ConfigureAwait(false) is { Length: 0 };

        write();

        if (onlyOurs && Hash(path) is { } hash)
        {
            record[file] = hash;
        }
        else
        {
            record.Remove(file);
        }

        Save(worktree, record);
    }

    /// <summary>The files git reports as changed only because Soffritto wrote them, relative to the worktree with '/'.</summary>
    public static async Task<IReadOnlyList<string>> UnchangedAsync(string worktree, CancellationToken ct = default)
    {
        var record = Read(worktree);
        var files = new List<string>();
        foreach (var file in record.Keys.Where(f => IsAsWritten(worktree, f, record)))
        {
            // A staged file is a person's choice: only the plain " M" and "??" are Soffritto's.
            if (await SourceCloneRepository.FileStatusAsync(worktree, file, ct).ConfigureAwait(false) is Modified or SourceCloneRepository.Untracked)
            {
                files.Add(file);
            }
        }

        return files;
    }

    /// <summary>Puts the files of <see cref="UnchangedAsync"/> back as git has them, so the worktree can be removed without --force. Error or null.</summary>
    public static async Task<string?> RestoreAsync(string worktree, Action<string> log, CancellationToken ct = default)
    {
        foreach (var file in await UnchangedAsync(worktree, ct).ConfigureAwait(false))
        {
            if (await SourceCloneRepository.RestoreFileAsync(worktree, file, ct).ConfigureAwait(false) is { } error)
            {
                return $"{file} in {worktree} not restored: {error}";
            }

            log($"{file}: the values written by Soffritto removed from {worktree}");
        }

        return null;
    }

    private static string Relative(string worktree, string path) => Path.GetRelativePath(worktree, path).Replace('\\', '/');

    private static bool IsAsWritten(string worktree, string file, Dictionary<string, string> record)
        => record.TryGetValue(file, out var written) && Hash(Path.Combine(worktree, file)) == written;

    private static string? Hash(string path)
    {
        try
        {
            return File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // One "<sha256> <file>" line per file. Without a readable record every change counts as a person's.
    private static Dictionary<string, string> Read(string worktree)
    {
        var record = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (RecordPath(worktree) is { } path && File.Exists(path))
            {
                foreach (var parts in File.ReadLines(path).Select(l => l.Split(' ', 2)).Where(p => p.Length == 2))
                {
                    record[parts[1]] = parts[0];
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            record.Clear();
        }

        return record;
    }

    private static void Save(string worktree, Dictionary<string, string> record)
    {
        if (RecordPath(worktree) is not { } path)
        {
            return;
        }

        try
        {
            var temporary = path + ".tmp";
            File.WriteAllLines(temporary, record.Select(r => $"{r.Value} {r.Key}"));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The env file is written all the same: at worst Destroy asks about it.
        }
    }

    private static string? RecordPath(string worktree)
        => GitDirectory.Resolve(worktree) is { } gitDirectory ? Path.Combine(gitDirectory, RecordName) : null;
}
