using Soffritto.Core.Configuration;

namespace Soffritto.Core;

/// <summary>
/// A repository's setup command (<see cref="SetupConfiguration"/>): the same one for the card's
/// button, for the commands that need a prepared checkout, and for the MCP tools.
/// </summary>
public static class RepositorySetup
{
    /// <summary>The repository's setup command; null if it has none.</summary>
    public static string? Of(RepositoryConfiguration repository)
        => repository.SetupCommand is { Length: > 0 } command ? command : null;

    /// <summary>
    /// The line to pass to cmd.exe for <paramref name="command"/>. A Docker worktree is created
    /// without what the setup produces: if its marker is missing, the setup runs first. Local
    /// clones are prepared by whoever works in them, and the command runs as it is.
    /// </summary>
    public static string CommandLine(RepositoryConfiguration repository, string command, EnvironmentKind kind)
        => kind == EnvironmentKind.Docker && Of(repository) is { } setup && repository.SetupMarker is { Length: > 0 } marker
            ? $"if exist \"{marker}\" ({command}) else ({setup} && {command})"
            : command;
}
