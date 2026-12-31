using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using Soffritto.Presentation;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Soffritto.Desktop.Infrastructure;

/// <summary>
/// The installation made with the Velopack Setup.exe: first launch after setup and updates
/// from the release. A build launched from bin\ or publish\ is not installed, and here it
/// does nothing.
/// </summary>
public static class Installation
{
    private static VelopackAsset? pending;
    private static bool applyOnExit = true;
    private static bool restartAfterApply;

    /// <summary>
    /// Update.exe must outlive the exe that launches it: the exe's kill-on-close job
    /// (ChildProcessJob) would close it right while it waits for that exit to install.
    /// </summary>
    public static IVelopackLocator Locator { get; } = new WindowsVelopackLocator(new DetachedProcess(), null);

    /// <summary>
    /// Another Soffritto.exe from the same folder is open. A launch that only brings it to the front must not
    /// apply a downloaded update on startup: Update.exe would kill the copy in use, and closing one that has
    /// been open for hours froze the whole machine.
    /// </summary>
    public static bool AnotherCopyRunning()
    {
        var self = Environment.ProcessPath;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(self)))
        {
            using (process)
            {
                try
                {
                    if (process.Id != Environment.ProcessId && string.Equals(process.MainModule?.FileName, self, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch
                {
                    // A copy that is closing, or that runs elevated, does not expose its path.
                }
            }
        }

        return false;
    }

    /// <summary>First launch after the Setup.exe: the setup opens on the Components tab.</summary>
    public static bool IsFirstRun { get; set; }

    public static bool IsInstalled => Locator.CurrentlyInstalledVersion is not null;

    /// <summary>The release that updates come from: release.ps1 sets it when packaging.</summary>
    public static string? UpdateRepository { get; } = typeof(Installation).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value is { Length: > 0 } url ? url : null;

    /// <summary>Installed with Setup.exe and with a release to update from.</summary>
    public static bool CanUpdate => IsInstalled && UpdateRepository is not null;

    public static string? InstalledVersion => Locator.CurrentlyInstalledVersion?.ToString();

    /// <summary>The version downloaded and not yet installed, null if there is none.</summary>
    public static string? PendingVersion => pending?.Version.ToString();

    /// <summary>The page of a release on GitHub, or the list of releases without a version.</summary>
    public static Uri? ReleasePage(string? version) => UpdateRepository is null
        ? null
        : new Uri(version is null ? $"{UpdateRepository.TrimEnd('/')}/releases" : $"{UpdateRepository.TrimEnd('/')}/releases/tag/v{version}");

    /// <summary>
    /// Looks for a release newer than the installed one and downloads it, unless it is the one
    /// already downloaded. Returns the version ready to install, null if the app is up to date.
    /// </summary>
    /// <param name="downloading">Called with the version, before a download starts.</param>
    /// <param name="progress">Download percentage, from a worker thread.</param>
    public static async Task<string?> CheckAndDownloadAsync(Action<string> downloading, Action<int> progress)
    {
        if (!CanUpdate)
        {
            throw new InvalidOperationException("This build does not update itself.");
        }

        var manager = Manager();
        var update = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
        if (update is null || update.TargetFullRelease.Version == pending?.Version)
        {
            return PendingVersion;
        }

        downloading(update.TargetFullRelease.Version.ToString());
        await manager.DownloadUpdatesAsync(update, progress).ConfigureAwait(false);
        pending = update.TargetFullRelease;
        return PendingVersion;
    }

    /// <summary>The app is closing to install the downloaded version: once installed, it reopens.</summary>
    public static void RestartAfterApply() => restartAfterApply = true;

    private static UpdateManager Manager() =>
        new(new GithubSource(UpdateRepository!, accessToken: null, prerelease: false), locator: Locator);

    /// <summary>
    /// The restart after a setup Save opens the new exe right away: installing at that moment
    /// would replace the files under the feet of the copy that just started.
    /// </summary>
    public static void SkipApplyOnExit() => applyOnExit = false;

    public static void ApplyOnExit()
    {
        if (!applyOnExit || pending is null || !IsInstalled)
        {
            return;
        }

        try
        {
            Manager().WaitExitThenApplyUpdates(pending, silent: true, restart: restartAfterApply);
        }
        catch
        {
            // The update stays downloaded: Velopack picks it up at the next start.
        }
    }

    private sealed class DetachedProcess : IProcessImpl
    {
        public string GetCurrentProcessPath() => Environment.ProcessPath!;

        public uint GetCurrentProcessId() => (uint)Environment.ProcessId;

        public void StartProcess(string exePath, IEnumerable<string> args, string workDir, bool showWindow)
        {
            var command = string.Join(' ', new[] { exePath }.Concat(args).Select(Quote));
            DetachedLauncher.Start(command, workDir, newConsole: false, hidden: !showWindow);
        }

        public void Exit(int exitCode) => Environment.Exit(exitCode);

        // The CommandLineToArgvW rules: backslashes before a quote are doubled.
        private static string Quote(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0)
            {
                return arg;
            }

            var quoted = new StringBuilder("\"");
            var backslashes = 0;
            foreach (var c in arg)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                quoted.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes).Append(c);
                backslashes = 0;
            }

            return quoted.Append('\\', backslashes * 2).Append('"').ToString();
        }
    }
}
