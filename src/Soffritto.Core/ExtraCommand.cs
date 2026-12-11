using Soffritto.Core.Configuration;

namespace Soffritto.Core;

/// <summary>
/// A repository's extra command (<see cref="FrontendConfiguration.ExtraCommand"/>): the same one
/// for the app's button and for the MCP tool.
/// </summary>
public static class ExtraCommand
{
    /// <summary>The repository's configured command; null if it has none.</summary>
    public static string? Of(RepositoryConfiguration repository)
        => repository is FrontendConfiguration { ExtraCommand: var extra } && extra.Trim() is { Length: > 0 } trimmed ? trimmed : null;

    /// <summary>The last word of the command, which names the button (npm run genapi -> genapi).</summary>
    public static string Name(string command) => command.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1];
}
