using Soffritto.Core.Configuration;

namespace Soffritto.Core;

/// <summary>
/// One of a repository's extra commands, for every type: the same ones for the card's buttons in
/// the app and for the MCP tool.
/// </summary>
/// <param name="Name">What the button and the MCP tool call it, unique in the repository.</param>
/// <param name="Line">The command line.</param>
public sealed record ExtraCommand(string Name, string Line)
{
    /// <summary>
    /// The repository's commands: <see cref="RepositoryConfiguration.ExtraCommand"/>, the short form for
    /// a single one, then <see cref="RepositoryConfiguration.ExtraCommands"/>.
    /// </summary>
    public static IReadOnlyList<ExtraCommand> Of(RepositoryConfiguration repository)
        => Entries(repository)
            .Where(e => e.Command.Trim().Length > 0)
            .Select(e => new ExtraCommand(e.Name ?? NameOf(e.Command), e.Command.Trim()))
            .ToList();

    /// <summary>The commands as written, incomplete ones included.</summary>
    public static IReadOnlyList<ExtraCommandConfiguration> Entries(RepositoryConfiguration repository)
        => [.. repository.ExtraCommand is { } single ? [new ExtraCommandConfiguration { Command = single }] : Array.Empty<ExtraCommandConfiguration>(), .. repository.ExtraCommands ?? []];

    /// <summary>The name of a command without one: its last word (npm run genapi -> genapi).</summary>
    public static string NameOf(string command) => command.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [.., var last] ? last : string.Empty;
}
