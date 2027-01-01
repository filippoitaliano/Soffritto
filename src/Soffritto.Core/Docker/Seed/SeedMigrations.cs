using System.Text.RegularExpressions;
using Soffritto.Core.Configuration;

namespace Soffritto.Core.Docker.Seed;

/// <summary>The migrations of the backend's development branch the configured seed is missing, per context.</summary>
public static partial class SeedMigrations
{
    [GeneratedRegex(@"^\d{14}_.+\.cs$", RegexOptions.CultureInvariant)]
    private static partial Regex MigrationFile();

    /// <summary>
    /// For each context, the development branch's migrations whose id is greater (ordinal order) than the last
    /// one the seed applied, based on the info written by "Verify seed".
    /// </summary>
    public static async Task<(IReadOnlyDictionary<string, IReadOnlyList<string>>? Missing, string? Error)> MissingOnDevAsync(
        AppConfiguration c,
        BackendConfiguration backend,
        bool fetch,
        CancellationToken ct = default)
    {
        if (backend.Seed is not { } seed)
        {
            return (null, $"{backend.Id} has no seed configured");
        }

        // Without a seed file every migration is missing from it: the slot database starts empty.
        var info = seed.Path.Length == 0 ? null : SeedInfo.Read(seed.Path);
        if (seed.Path.Length > 0 && info is null)
        {
            return (null, "seed not verified");
        }

        if (fetch && c.CloneEntryOf(backend).SourceClone is { Length: > 0 } bare && await SourceCloneRepository.FetchAsync(bare, ct: ct).ConfigureAwait(false) is { } fetchError)
        {
            return (null, fetchError);
        }

        var (dev, error) = await DevMigrationsAsync(c, backend, ct).ConfigureAwait(false);
        if (dev is null)
        {
            return (null, error);
        }

        var missing = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (context, ids) in dev)
        {
            missing[context] = After(ids, info?.LastMigrations.GetValueOrDefault(context));
        }

        return (missing, null);
    }

    /// <summary>The ids of the development branch's migrations per context, from the file names in the source clone (no checkout).</summary>
    public static async Task<(IReadOnlyDictionary<string, IReadOnlyList<string>>? Migrations, string? Error)> DevMigrationsAsync(AppConfiguration c, BackendConfiguration backend, CancellationToken ct = default)
    {
        var clone = c.CloneEntryOf(backend);
        if (clone.SourceClone is not { Length: > 0 } bare)
        {
            return (null, $"{backend.Id} has no source clone: the migrations of its development branch cannot be read");
        }

        // Said here, once: git's own error for a missing ref does not tell what to change.
        var reference = GitConventions.RemoteReference(clone.DevBranch);
        if (await SourceCloneRepository.RevParseAsync(bare, reference, ct).ConfigureAwait(false) is null)
        {
            return (null, $"{clone.RemoteDevBranch}, the development branch of {backend.Id}, is not in its source clone: set the right branch on its card in the setup");
        }

        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var context in backend.Contexts)
        {
            var (names, error) = await SourceCloneRepository.ListFilesAsync(bare, reference, backend.PartPath is { } part ? $"{part}/{context.Migrations}" : context.Migrations, ct).ConfigureAwait(false);
            if (error is not null)
            {
                return (null, $"{context.Name} migrations on {clone.RemoteDevBranch}: {error}");
            }

            result[context.Name] = names
                .Where(n => MigrationFile().IsMatch(n) && !n.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase))
                .Select(n => n[..^3])
                .Order(StringComparer.Ordinal)
                .ToList();
        }

        return (result, null);
    }

    /// <summary>The ids after <paramref name="last"/> in ordinal order; all of them if the seed has none.</summary>
    public static IReadOnlyList<string> After(IEnumerable<string> ids, string? last)
        => ids.Where(id => last is null || string.CompareOrdinal(id, last) > 0).Order(StringComparer.Ordinal).ToList();
}
