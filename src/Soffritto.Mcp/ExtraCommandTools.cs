using System.ComponentModel;
using ModelContextProtocol.Server;
using Soffritto.Core;
using Soffritto.Core.Configuration;

namespace Soffritto.Mcp;

/// <summary>
/// A repository's extra commands (the accessory ones on its card in the app), on local and
/// Docker environments, run as an operation in the worker process.
/// </summary>
[McpServerToolType]
public static class ExtraCommandTools
{
    private const int TimeoutSeconds = 900;

    [McpServerTool(Name = "run_extra_command", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Runs one of the extra commands of a repository in the environment (the same as the accessory commands on the repository's card in the app; list_environments shows them as extraCommands, each with its name) in the repository folder: the clone for a local environment, the worktree for a Docker environment (where, if the setup marker such as node_modules is missing, it runs the setup first). Any repository type can have them (e.g. tests, a code generator, a firmware build). It works on local environments too and may rewrite files in the repository. Responds with the result and the output; if it takes longer than the wait, with the operation to follow with operation_status.")]
    public static async Task<string> RunExtraCommand(
        [Description("Environment number, local or Docker.")] int number,
        [Description("Catalog id of the repository (see list_environments); empty = the only repository in the environment that has the command.")] string? repository = null,
        [Description("Name of the command (extraCommands in list_environments); empty = the only one.")] string? command = null,
        [Description("Seconds to wait for completion before responding (0-110): if the command takes longer, the response contains the id to follow with operation_status.")] int waitSeconds = 90,
        CancellationToken cancellationToken = default)
    {
        if (EnvironmentTools.LoadConfiguration(out var error) is not { } configuration)
        {
            return EnvironmentTools.Serialize(new { error });
        }

        if (configuration.Environment(number) is not { } environment)
        {
            return EnvironmentTools.Serialize(new { error = $"environment {number} is not configured" });
        }

        var available = configuration.RepositoriesOf(environment)
            .SelectMany(r => ExtraCommand.Of(r.Repository).Select(e => (Repository: r, Extra: e)))
            .ToList();
        var matches = available
            .Where(a => string.IsNullOrWhiteSpace(repository) || string.Equals(a.Repository.Id, repository.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(a => string.IsNullOrWhiteSpace(command) || string.Equals(a.Extra.Name, command.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count != 1)
        {
            var list = available.Count == 0 ? "none" : string.Join(", ", available.Select(a => $"{a.Repository.Id}: {a.Extra.Name}"));
            return EnvironmentTools.Serialize(new
            {
                error = matches.Count == 0
                    ? $"no such extra command in environment {number} (extra commands, by repository: {list})"
                    : $"specify 'repository' and 'command': extra commands of environment {number}, by repository: {list}",
            });
        }

        var (target, extra) = matches[0];

        if (!Directory.Exists(target.Path))
        {
            return EnvironmentTools.Serialize(new { error = $"folder {target.Path} does not exist" });
        }

        var snapshot = await Operations.StartAsync(
            OperationCatalog.Extra,
            extra.Name,
            number,
            new ExtraArgs(number, target.Id, extra.Name),
            waitSeconds,
            cancellationToken).ConfigureAwait(false);
        return EnvironmentTools.Serialize(snapshot);
    }

    /// <summary>Runs the extra command in the worker process (see <see cref="OperationCatalog"/>).</summary>
    internal static async Task<(string? Error, object? Result)> RunAsync(AppConfiguration configuration, ExtraArgs args, Action<string> log, CancellationToken ct)
    {
        if (configuration.Environment(args.Number) is not { } environment
            || configuration.RepositoriesOf(environment).FirstOrDefault(r => string.Equals(r.Id, args.Repository, StringComparison.OrdinalIgnoreCase)) is not { } target
            || ExtraCommand.Of(target.Repository).FirstOrDefault(e => string.Equals(e.Name, args.Command, StringComparison.OrdinalIgnoreCase)) is not { Line: var command })
        {
            return ($"{args.Repository} no longer has the extra command {args.Command} in environment {args.Number}", null);
        }

        // The server inherits NoDefaultCurrentDirectoryInExePath from Claude Code: with that variable cmd
        // does not look for commands in the current folder, so scripts that call a local .bat
        // (e.g. "cd envs && dev") fail, while they work from the app's button.
        var commandLine = $"set \"NoDefaultCurrentDirectoryInExePath=\" && {RepositorySetup.CommandLine(target.Repository, command, environment.Kind)}";
        log($"{commandLine} in {target.Path}");
        var outcome = await ProcessRunner.RunAsync(
            "cmd.exe",
            $"/d /s /c \"{commandLine}\"",
            target.Path,
            TimeoutSeconds,
            onOutputLine: log,
            cancellationToken: ct).ConfigureAwait(false);
        return outcome.Success
            ? (null, new { result = $"{command} succeeded", folder = target.Path })
            : ($"{command} failed (exit {outcome.ExitCode}): {outcome.Tail(10)}", null);
    }
}
