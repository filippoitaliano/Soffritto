using Soffritto.Core.Configuration;

namespace Soffritto.Presentation;

/// <summary>How the frontend dev server, the app and its bundler, and a generic service are recognised in the process snapshot.</summary>
public static class RepoProcesses
{
    public static bool IsFrontend(ProcessRow p, string frontendPath, FrontendConfiguration settings)
        => ConsoleServices.Is(p, "node.exe")
            && ConsoleServices.Under(p.CommandLine, frontendPath)
            && p.CommandLine.Contains(settings.DevServerProcessHint, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The service of a generic repository: a process named <paramref name="process"/> whose
    /// command line or executable lies in the clone (e.g. a desktop app's Debug build), or any process
    /// with that name under the service's console. Without a name, any process under the console
    /// other than another console: npm's node processes have relative command lines and are found
    /// only that way.
    /// </summary>
    /// <param name="underConsole">The processes under the service's console (<see cref="ConsoleServices.UnderConsole"/>).</param>
    public static bool IsGenericService(ProcessRow p, ISet<int> underConsole, string path, string? process)
        => process is { Length: > 0 }
            ? ConsoleServices.Is(p, process)
                && (underConsole.Contains(p.ProcessId) || ConsoleServices.Under(p.CommandLine, path) || ConsoleServices.Under(p.ExecutablePath, path))
            : underConsole.Contains(p.ProcessId) && !ConsoleServices.Is(p, "cmd.exe") && !ConsoleServices.Is(p, "conhost.exe");

    public static bool IsApp(ProcessRow p, string appPath)
        => ConsoleServices.Is(p, "node.exe") && ConsoleServices.Under(p.CommandLine, appPath);

    // react-native start, launched by npm run start or started on its own by run-android. The node of
    // cli.js gets the argument in quotes, the cross-env one does not.
    public static bool IsMetro(ProcessRow p, string appPath)
        => IsApp(p, appPath)
            && (p.CommandLine.Contains(" start", StringComparison.OrdinalIgnoreCase)
                || p.CommandLine.Contains(" \"start\"", StringComparison.OrdinalIgnoreCase));
}
