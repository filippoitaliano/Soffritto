namespace Soffritto.Core;

/// <summary>The tool's git conventions.</summary>
public static class GitConventions
{
    /// <summary>The development branch of a repository that does not name its own (developmentBranch in the catalog).</summary>
    public const string DefaultDevelopmentBranch = "dev";

    /// <summary>The remote-tracking branch of <paramref name="branch"/>.</summary>
    public static string RemoteBranch(string branch) => $"origin/{branch}";

    /// <summary>The full ref of <see cref="RemoteBranch"/>.</summary>
    public static string RemoteReference(string branch) => $"refs/remotes/{RemoteBranch(branch)}";

    /// <summary>The rules of git check-ref-format a typed name can break; quotes too, because the name goes on a command line.</summary>
    public static bool IsBranchName(string name)
        => name.Length > 0
            && name[0] is not ('-' or '/' or '.')
            && name[^1] is not ('/' or '.')
            && !name.EndsWith(".lock", StringComparison.Ordinal)
            && !name.Contains("..", StringComparison.Ordinal)
            && !name.Contains("//", StringComparison.Ordinal)
            && !name.Contains("/.", StringComparison.Ordinal)
            && !name.Contains("@{", StringComparison.Ordinal)
            && !name.Any(ch => ch <= ' ' || ch == '\x7f' || "~^:?*[\\\"".Contains(ch));
}
