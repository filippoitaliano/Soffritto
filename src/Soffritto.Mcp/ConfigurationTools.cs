using System.ComponentModel;
using ModelContextProtocol.Server;
using Soffritto.Core.Configuration;

namespace Soffritto.Mcp;

/// <summary>
/// The configuration itself: reading it, checking a file that should replace it and importing that file, like
/// “Import json…” and Save in the app's setup (<see cref="ConfigurationImport"/>).
/// </summary>
[McpServerToolType]
public static class ConfigurationTools
{
    private const string FileDescription = "Full path of the configuration file (json) to import.";

    [McpServerTool(Name = "get_configuration", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The configuration every environment comes from: clones folder (root), repository catalog, environments, Docker, tunnel pool and Azure DevOps, with the path of its file (configFile). Use it to see how a repository is configured and which keys an entry takes; list_environments is enough for folders and ids. It answers even when the configuration is not valid, with the errors. The Azure DevOps PAT is never returned. To change the configuration do not edit configFile: write the whole new configuration to another file (a copy of configFile with the changes), then check_configuration and import_configuration.")]
    public static string GetConfiguration()
    {
        if (ConfigurationFiles.DataFolderProblem is { } problem)
        {
            return EnvironmentTools.Serialize(new { error = problem });
        }

        var configuration = ConfigurationFiles.TryLoad(out var error);
        return configuration is null
            ? EnvironmentTools.Serialize(new { configFile = ConfigurationFiles.ConfigPath, error = error ?? "there is no configuration yet: fill in the app's setup or import a file" })
            : EnvironmentTools.Serialize(new
            {
                configFile = ConfigurationFiles.ConfigPath,
                errors = NullIfEmpty(configuration.Validate()),
                warnings = NullIfEmpty(configuration.Warnings()),
                configuration = ConfigurationImport.WithoutSecrets(configuration),
            });
    }

    [McpServerTool(Name = "check_configuration", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Checks a configuration file without applying it: the errors that prevent the import, the warnings, every value that would change compared with the current configuration (what, before, after; no 'before' for something added, no 'after' for something removed) and the clones not on disk yet. The file must hold the whole configuration, not only the part to change: a repository or local environment it lacks is removed from the configuration (its folders stay on disk). Docker environments, pool tunnels and the PAT of this machine are kept whatever the file says. Without errors it returns a confirmation code: show the changes to the person, and only if they agree call import_configuration with the same file and the code.")]
    public static string CheckConfiguration([Description(FileDescription)] string file)
    {
        if (ConfigurationFiles.DataFolderProblem is { } problem)
        {
            return EnvironmentTools.Serialize(new { error = problem });
        }

        var plan = ConfigurationImport.Plan(file.Trim());
        var redirected = plan.Code.Length > 0 ? ConfigurationImport.RedirectedFolder() : null;
        return EnvironmentTools.Serialize(View(file, plan, null, redirected is null ? null : ConfigurationImport.RedirectedMessage(redirected)));
    }

    [McpServerTool(Name = "import_configuration", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Replaces the configuration with the one in a file, like “Import json…” and Save in the app's setup, after check_configuration: 'confirm' is the code it returned, to pass only after the person has seen the changes and agreed. If the file or the configuration changed since then, nothing is written and the response has the new changes with their code. The previous configuration is kept in the file named by 'backup': importing that file goes back. It clones nothing and touches no folder. The tools of this server use the new configuration at once; an open app uses it after a restart.")]
    public static async Task<string> ImportConfiguration(
        [Description(FileDescription)] string file,
        [Description("Confirmation code returned by check_configuration for this file, after the person has agreed.")] string confirm,
        CancellationToken cancellationToken = default)
    {
        if (ConfigurationFiles.DataFolderProblem is { } problem)
        {
            return EnvironmentTools.Serialize(new { error = problem });
        }

        var hadConfiguration = File.Exists(ConfigurationFiles.ConfigPath);
        var (plan, error) = await ConfigurationImport.ApplyAsync(file.Trim(), confirm.Trim(), cancellationToken).ConfigureAwait(false);
        if (error is not null || plan.Code.Length == 0)
        {
            return EnvironmentTools.Serialize(View(file, plan, error is null ? null : $"nothing imported: {error}", null));
        }

        return EnvironmentTools.Serialize(new
        {
            imported = file,
            configFile = ConfigurationFiles.ConfigPath,
            backup = hadConfiguration ? ConfigurationImport.BackupPath : null,
            warnings = NullIfEmpty(plan.Warnings),
            missingFolders = NullIfEmpty(plan.MissingFolders),
            next = "tell the person that an open app still shows the previous configuration: it asks to restart when its setup is opened"
                + (plan.MissingFolders.Count > 0 ? ", and Save there clones the missing folders" : string.Empty),
        });
    }

    private static object View(string file, ImportPlan plan, string? error, string? cannotImport) => new
    {
        file,
        error,
        errors = NullIfEmpty(plan.Errors),
        warnings = NullIfEmpty(plan.Warnings),
        changes = NullIfEmpty(plan.Changes),
        missingFolders = NullIfEmpty(plan.MissingFolders),
        confirm = plan.Code.Length > 0 && cannotImport is null ? plan.Code : null,
        next = plan.Errors.Count > 0 ? "fix the file and check it again"
            : plan.Code.Length == 0 ? "nothing to import: the file matches the current configuration"
            : cannotImport ?? "show the changes to the person; only if they agree, call import_configuration with the same file and confirm = this code",
    };

    private static IReadOnlyList<T>? NullIfEmpty<T>(IReadOnlyList<T> items) => items.Count > 0 ? items : null;
}
