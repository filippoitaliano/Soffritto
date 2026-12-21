using System.Collections.ObjectModel;
using System.Windows.Input;
using Soffritto.Desktop.Infrastructure;
using Soffritto.Presentation;

namespace Soffritto.Desktop.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    // Reads outlive the command that requested them: they stop only with the window.
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<int, EnvironmentRuntime> runtimes = [];
    private readonly DialogPrompt prompt = new();
    private readonly IClipboard clipboard = new ClipboardText();
    private readonly PlaywrightPreviewController playwrightPreview;

    // Wakes the process scan right after a start or a stop, without waiting for the next round.
    private readonly SemaphoreSlim scanRequested = new(0);
    private int activeOperations;

    public MainViewModel(IReadOnlyList<EnvironmentLayout> layouts)
    {
        baseTitle = Soffritto.Core.Configuration.ConfigurationFiles.IsDataFolderOverridden
            ? $"{App.ProductName} · data: {Soffritto.Core.Configuration.ConfigurationFiles.DataFolder}"
            : App.ProductName;

        // Observable: Docker environments are added and removed without a restart.
        Environments = new ObservableCollection<EnvironmentViewModel>(layouts
            .Select(layout => new EnvironmentViewModel(layout, BeginOperation, EndOperation)));

        foreach (var environment in Environments)
        {
            Attach(environment);
        }

        Docker = new DockerPanelViewModel(
            lifetime.Token,
            definition => AddEnvironment(EnvironmentDiscovery.LayoutOf(ActiveConfiguration.Current, definition)),
            number =>
            {
                if (runtimes.TryGetValue(number, out var runtime))
                {
                    runtime.Controller.Refresh(full: true);
                }
            });
        playwrightPreview = new PlaywrightPreviewController(Environments.SelectMany(e => e.Previews).ToList());
        PullRequests = new PullRequestsViewModel(Environments, CheckoutAsync, createDocker: Docker.CreateForBranchesAsync);
        Notifications = new PullRequestNotifications(
            System.IO.Path.Combine(Soffritto.Core.Configuration.ConfigurationFiles.DataFolder, "notifiche.json"));
        PullRequests.AlertsRead += Notifications.Update;
        var settings = AppSettings.Current;
        Meeting = new StoryPointsMeetingViewModel(
            AzureDevOpsAccess.ReadStoriesAsync,
            AzureDevOpsAccess.SaveStoryPointsAsync,
            Browser.OpenCommand,
            AzureDevOpsAccess.WorkItemUrl,
            settings.MeetingInitials,
            !ThemeManager.IsDark,
            (initials, _) => settings.MeetingInitials = initials);

        RefreshAllCommand = new AsyncCommand(() =>
        {
            RefreshAll();
            return Task.CompletedTask;
        });

        foreach (var environment in Environments)
        {
            foreach (var card in environment.Repos)
            {
                card.RefreshExistence();
            }
        }
    }

    /// <summary>The “Demo” chip in the header: only the Ctrl+D demo shows it.</summary>
    public string DemoVisibility => "Collapsed";

    /// <summary>The header's “+”, which the demo hides.</summary>
    public string NewDockerVisibility => "Visible";

    /// <summary>
    /// The “Notifications”, “Pull request” and “Story points” buttons of the top bar: they read the work
    /// items and the pull requests of the configured server (AzureDevOpsAccess), so without that
    /// configuration they are hidden instead of opening a panel that can only show an error.
    /// </summary>
    public string WorkItemPanelsVisibility => AzureDevOpsAccess.IsAvailable ? "Visible" : "Collapsed";

    private readonly string baseTitle;

    public string WindowTitle => baseTitle;

    /// <summary>With no environments (first launch, configuration to fix) the columns make way for the invitation to the setup.</summary>
    public string EmptyVisibility => Environments.Count == 0 ? "Visible" : "Collapsed";

    /// <summary>The app version (the csproj Version) for the window title: "v1.0.0".</summary>
    public string AppVersion { get; } =
        $"v{System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "?"}";

    public ObservableCollection<EnvironmentViewModel> Environments { get; }

    public PullRequestsViewModel PullRequests { get; }

    /// <summary>The global Docker actions: environment creation (the “+”), seed, disk space, log and tunnel pool (setup).</summary>
    public DockerPanelViewModel Docker { get; }

    public PullRequestNotifications Notifications { get; }

    public StoryPointsMeetingViewModel Meeting { get; }

    /// <summary>
    /// Fixed width of a column (DIP), between the old limits of 480 and 720: cards always have
    /// the same shape, and many columns go past the window's edge (ZoomCanvas).
    /// </summary>
    public const double ColumnWidth = 550;

    public ICommand RefreshAllCommand { get; }

    public void Start()
    {
        foreach (var environment in Environments)
        {
            ApplyLifecycle(environment, ReadLifecycle(environment));
        }

        RefreshAll();
        _ = FollowLifecycleAsync(lifetime.Token);
        _ = ScanProcessesAsync(lifetime.Token);
        _ = RefreshPeriodicallyAsync(lifetime.Token);
        _ = playwrightPreview.RunAsync(lifetime.Token);
        _ = SystemLoad.Current.RunAsync(lifetime.Token);
        Docker.Start();
        WatchConfiguration();
    }

    public void Shutdown()
    {
        // Before stopping everything: with an action running in the app, the cleanup is skipped.
        if (AppSettings.Current.DockerCleanupOnExit && !AppSettings.Current.IsDemo && activeOperations == 0 && !Docker.IsWorking)
        {
            try
            {
                DockerCleanup.StartDetached(TimeSpan.FromSeconds(8));
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException or UnauthorizedAccessException)
            {
            }
        }

        lifetime.Cancel();
        configurationWatcher?.Dispose();

        foreach (var environment in Environments)
        {
            environment.CloseNote();
        }
    }

    /// <summary>Moves environment <paramref name="number"/> to the given branches: see <see cref="EnvironmentController.CheckoutAsync"/>.</summary>
    public Task<ActionOutcome> CheckoutAsync(int number, IReadOnlyList<(string Repository, string Branch)> targets)
        => runtimes.TryGetValue(number, out var runtime)
            ? runtime.Controller.CheckoutAsync(targets)
            : Task.FromResult(ActionOutcome.Failed($"Environment {number} no longer exists"));

    /// <summary>
    /// A new column (a freshly created Docker environment), without a restart: controller, tools,
    /// PR panel and previews see it right away. Must be called on the UI thread.
    /// </summary>
    public void AddEnvironment(EnvironmentLayout layout)
    {
        if (runtimes.ContainsKey(layout.Number))
        {
            return;
        }

        var environment = new EnvironmentViewModel(layout, BeginOperation, EndOperation);
        Attach(environment);

        var index = 0;
        while (index < Environments.Count && Environments[index].Number < environment.Number)
        {
            index++;
        }

        Environments.Insert(index, environment);
        PullRequests.Track(environment);
        playwrightPreview.Replace(Environments.SelectMany(e => e.Previews).ToList());
        OnPropertyChanged(nameof(EmptyVisibility));

        ApplyLifecycle(environment, ReadLifecycle(environment));
        foreach (var card in environment.Repos)
        {
            card.RefreshExistence();
        }

        runtimes[environment.Number].Controller.Refresh(full: true);
        RequestScan();
    }

    /// <summary>
    /// Removes the column of a (destroyed) environment: its reads stop with its token.
    /// Must be called on the UI thread.
    /// </summary>
    public void RemoveEnvironment(int number)
    {
        if (!runtimes.Remove(number, out var runtime))
        {
            return;
        }

        runtime.Lifetime.Cancel();
        var environment = Environments.First(e => e.Number == number);
        environment.CloseNote();
        PullRequests.Untrack(environment);
        Environments.Remove(environment);
        playwrightPreview.Replace(Environments.SelectMany(e => e.Previews).ToList());
        OnPropertyChanged(nameof(EmptyVisibility));
    }

    private static Soffritto.Core.Docker.LifecycleView? ReadLifecycle(EnvironmentViewModel environment)
        => environment.IsDocker && !AppSettings.Current.IsDemo ? Soffritto.Core.Docker.EnvironmentLifecycle.Read(environment.Number) : null;

    // The creation or destroy of a Docker environment may run in this app, in the MCP worker or in the CLI:
    // the lifecycle file is the only place all of them write, so the columns read it every second. A writer
    // that dies leaves no event behind, which is why this is a poll and not a file watcher.
    private async Task FollowLifecycleAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                var docker = new List<EnvironmentViewModel>();
                UiThread.Run(() => docker.AddRange(Environments.Where(e => e.IsDocker)));
                var read = docker.Select(e => (Environment: e, View: ReadLifecycle(e))).ToList();
                UiThread.Run(() =>
                {
                    foreach (var (environment, view) in read)
                    {
                        if (Environments.Contains(environment))
                        {
                            ApplyLifecycle(environment, view);
                        }
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // When an operation stops running the cards go back to normal and are read again: the folders changed meanwhile.
    private void ApplyLifecycle(EnvironmentViewModel environment, Soffritto.Core.Docker.LifecycleView? view)
    {
        var wasRunning = environment.IsLifecycleRunning;
        environment.Lifecycle = view;
        if (wasRunning && !environment.IsLifecycleRunning && runtimes.TryGetValue(environment.Number, out var runtime))
        {
            runtime.Controller.Refresh(full: true);
        }
    }

    private System.IO.FileSystemWatcher? configurationWatcher;
    private CancellationTokenSource? configurationDebounce;

    // Docker environments are also created and destroyed from outside (MCP server, CLI): config.json
    // is watched and the Docker columns follow the file. Local environments change only through the
    // setup, which restarts the app.
    private void WatchConfiguration()
    {
        if (Soffritto.Core.Configuration.ConfigurationFiles.DataFolderProblem is not null)
        {
            return;
        }

        var path = Soffritto.Core.Configuration.ConfigurationFiles.ConfigPath;
        configurationWatcher = new System.IO.FileSystemWatcher(System.IO.Path.GetDirectoryName(path)!, System.IO.Path.GetFileName(path))
        {
            NotifyFilter = System.IO.NotifyFilters.LastWrite | System.IO.NotifyFilters.FileName | System.IO.NotifyFilters.Size,
        };
        configurationWatcher.Changed += (_, _) => ConfigurationChanged();
        configurationWatcher.Created += (_, _) => ConfigurationChanged();
        configurationWatcher.Renamed += (_, _) => ConfigurationChanged();
        configurationWatcher.EnableRaisingEvents = true;
    }

    // The write is tmp + move: read it again once, shortly after the last event.
    private void ConfigurationChanged()
    {
        var debounce = new CancellationTokenSource();
        Interlocked.Exchange(ref configurationDebounce, debounce)?.Cancel();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(400, debounce.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (Soffritto.Core.Configuration.ConfigurationFiles.TryLoad(out _) is { } file && !lifetime.IsCancellationRequested)
            {
                UiThread.Run(() => FollowDockerEnvironments(file));
            }
        });
    }

    private void FollowDockerEnvironments(Soffritto.Core.Configuration.AppConfiguration file)
    {
        var current = ActiveConfiguration.Current;
        var docker = Soffritto.Core.Configuration.EnvironmentKind.Docker;
        var removed = current.Environments
            .Where(e => e.Kind == docker && file.Environment(e.Number) is null)
            .Select(e => e.Number)
            .ToList();
        foreach (var number in removed)
        {
            current.Environments.RemoveAll(e => e.Number == number);
            RemoveEnvironment(number);
        }

        foreach (var added in file.Environments.Where(e => e.Kind == docker && current.Environment(e.Number) is null).ToList())
        {
            current.Environments.Add(added);
            AddEnvironment(EnvironmentDiscovery.LayoutOf(current, added));
        }
    }

    // Controller and tools of a column, with a token of its own linked to the window's:
    // a removed column stops its reads without touching the others.
    private void Attach(EnvironmentViewModel environment)
    {
        var columnLifetime = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var controller = new EnvironmentController(environment, prompt, clipboard, columnLifetime.Token);
        var devTools = new DevToolsController(environment, RequestScan, controller.RefreshTunnel, columnLifetime.Token);
        controller.StopServices = devTools.StopEverythingAsync;
        controller.DatabaseOffline = environment.Docker is not null
            ? () => devTools.DatabaseOffline
            : () => DockerOwningDatabaseOf(environment)?.Tools.DatabaseOffline;
        devTools.RefreshColumn = () =>
        {
            controller.Refresh(full: false);
            foreach (var follower in FollowersOf(environment))
            {
                follower.Controller.Refresh(full: false);
            }
        };
        runtimes[environment.Number] = new EnvironmentRuntime(controller, devTools, columnLifetime);

        if (environment.Docker is { } docker)
        {
            docker.DestroyCommand = new AsyncCommand(() => DestroyDockerAsync(environment.Number));
            docker.RepairEnvCommand = new AsyncCommand(() => RepairEnvAsync(environment, controller, columnLifetime.Token));
        }
    }

    // A local environment whose backend points to the database in a Docker slot's container
    // (127.0.0.1,<slot db port>) follows that environment's phase: a database that is off or
    // starting counts as "not read", and it is read again when the database comes back.
    private EnvironmentRuntime? DockerOwningDatabaseOf(EnvironmentViewModel local)
    {
        if (LocalDatabasePort(local) is not { } port)
        {
            return null;
        }

        var owner = Environments.FirstOrDefault(e => e.Docker?.Slot?.DatabasePort == port);
        return owner is not null && runtimes.TryGetValue(owner.Number, out var runtime) ? runtime : null;
    }

    private List<EnvironmentRuntime> FollowersOf(EnvironmentViewModel docker)
    {
        if (docker.Docker?.Slot?.DatabasePort is not { } port)
        {
            return [];
        }

        return Environments
            .Where(e => e.Docker is null && LocalDatabasePort(e) == port && runtimes.ContainsKey(e.Number))
            .Select(e => runtimes[e.Number])
            .ToList();
    }

    private static int? LocalDatabasePort(EnvironmentViewModel local)
        => local.Repos.FirstOrDefault(r => r.Type == Soffritto.Core.Configuration.RepositoryType.Backend && r.IsPrimary)?.Location is { Settings: Soffritto.Core.Configuration.BackendConfiguration backend } location
            ? Soffritto.Core.Docker.DatabaseGuard.LocalPortOf(location.Path, Soffritto.Core.Configuration.AppConfiguration.ToProbeOptions(backend))
            : null;

    /// <summary>
    /// “Destroy” for a Docker environment: a check for no changes (code that would be lost),
    /// confirmation with the summary, the Compose Watch console and programs open on its folders
    /// closed, then the destruction. When the check finds problems the confirmation lists them and
    /// becomes “Destroy anyway”, which removes the worktrees with --force. The column
    /// disappears when the entry leaves config.json; the details go to the column's “Logs”, the outcome of the destruction to the log of the setup's “Docker” tab.
    /// A refusal or an error is also shown in a window: the next read of the column would erase it from the activity line.
    /// </summary>
    public async Task DestroyDockerAsync(int number)
    {
        if (Environments.FirstOrDefault(e => e.Number == number) is not { Docker: { } docker } environment)
        {
            return;
        }

        if (!environment.IsNotBusy)
        {
            environment.ActivityLine = $"Environment {number} not destroyed: an action is in progress";
            return;
        }

        if (docker.Slot is not { } slot)
        {
            var slotError = docker.SlotError ?? "slot cannot be computed";
            environment.Report($"Environment {number} not destroyed: {slotError}");
            await ShowDestroyErrorAsync(number, slotError).ConfigureAwait(false);
            return;
        }

        void Log(string line) => environment.Report($"destroy: {line}");

        environment.BeginOperation();
        try
        {
            environment.Report("destroy: checking that no worktree has code to lose…");
            var configuration = ActiveConfiguration.Current;
            var (ok, problems) = await Task.Run(
                () => Soffritto.Core.Docker.DockerEnvironmentProvisioner.CheckDestroyableAsync(configuration, number, lifetime.Token),
                lifetime.Token).ConfigureAwait(false);
            var force = !ok;
            if (force)
            {
                environment.Report($"destroy: work that would be lost: {string.Join("; ", problems)}");
            }

            // A program closed by hand can stay alive without windows (an editor extension keeping
            // it up): instead of blocking, the confirmation lists them and Destroy terminates them.
            var holders = await Task.Run(() => DockerFolderHolders.Find(ProcessTable.ReadAll(), slot), lifetime.Token).ConfigureAwait(false);
            var removed = new List<ConfirmationRow>
            {
                new($"project {slot.Project}", "compose", "containers and database volume"),
                new("api and web images", "images"),
            };
            removed.AddRange(slot.Repositories.Select(r => new ConfirmationRow(r.Path, "worktree", force ? "with --force" : "without --force")));
            removed.Add(new(slot.ComposeFolder, "slot", "with the env_files"));
            removed.Add(new("environment ports released", "pool"));
            removed.Add(new("environment note", "note"));
            removed.Add(new("entry removed from config.json, column closed", "config"));

            var confirmed = await prompt.ConfirmAsync(
                new Confirmation(
                    force ? $"Destroy environment {number} anyway?" : $"Destroy environment {number}",
                    force
                        ? $"Docker environment {number} has work that would be lost. Destroy anyway removes the worktrees with --force: modified and untracked files are deleted, commits stay only in the branches of the source clones. The database is regenerated from the seed with a new environment."
                        : $"Docker environment {number} is removed entirely; the database is regenerated from the seed with a new environment. The branches in the source clones are kept.",
                    [
                        new("Work that would be lost", ProblemRows(problems)),
                        new("Programs to close, without saving", holders.Select(h => new ConfirmationRow($"{h.Name} on {h.Folder}", h.ProcessId.ToString(), "with children")).ToList()),
                        new("What gets removed", removed),
                    ],
                    force ? "Destroy anyway" : "Destroy"),
                lifetime.Token).ConfigureAwait(false);
            if (!confirmed)
            {
                environment.Report($"Environment {number} not destroyed: cancelled");
                return;
            }

            // Before down: with the watch running, a rebuild rule would restart the web halfway through, and
            // an open watch or log console would block the deletion of the slot folder.
            Log(await Task.Run(() => DockerWatchConsole.StopAll(ProcessTable.Read([]), slot), lifetime.Token).ConfigureAwait(false));
            if (holders.Count > 0)
            {
                Log(await Task.Run(() => DockerFolderHolders.Stop(ProcessTable.ReadAll(), slot, holders), lifetime.Token).ConfigureAwait(false));
            }

            var error = await Task.Run(
                () => Soffritto.Core.Docker.DockerEnvironmentProvisioner.DestroyAsync(
                    configuration,
                    number,
                    removed => UiThread.Run(() =>
                    {
                        ActiveConfiguration.Current.Environments.RemoveAll(e => e.Number == removed && e.Kind == Soffritto.Core.Configuration.EnvironmentKind.Docker);
                        RemoveEnvironment(removed);
                    }),
                    Log,
                    lifetime.Token,
                    force),
                lifetime.Token).ConfigureAwait(false);
            if (error is not null)
            {
                environment.Report($"Environment {number} not destroyed: {error}");
                await ShowDestroyErrorAsync(number, error).ConfigureAwait(false);
            }
            else
            {
                // The column is gone (its note already closed and saved): the note file goes too, so a
                // new environment with the same number does not inherit it. The outcome stays in the
                // setup's Docker log, the operations log is discarded.
                var noteError = EnvironmentNote.Delete(number.ToString());
                Docker.AppendLog(noteError is null
                    ? $"Environment {number} destroyed with its note; the branches in the source clones are kept"
                    : $"Environment {number} destroyed; the branches in the source clones are kept; note not deleted: {noteError}");
                UiThread.Run(() => OperationLogs.Remove(number));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            environment.Report($"Environment {number} not destroyed: {ex.Message}");
            await ShowDestroyErrorAsync(number, ex.Message).ConfigureAwait(false);
        }
        finally
        {
            environment.EndOperation();
        }
    }

    // A problem "<repository>: <reason>" gets the repository as its badge.
    private static List<ConfirmationRow> ProblemRows(IReadOnlyList<string> problems)
        => problems.Select(p => p.IndexOf(": ", StringComparison.Ordinal) is var colon and > 0
                ? new ConfirmationRow(p[(colon + 2)..], p[..colon])
                : new ConfirmationRow(p))
            .ToList();

    // The error stops the destruction where it happened: what was removed before it stays removed,
    // the column's “Logs” has every step, and Destroy can be pressed again.
    private Task ShowDestroyErrorAsync(int number, string error)
        => prompt.InformAsync(
            new Confirmation(
                $"Environment {number} not destroyed",
                "Destroy stopped at this error. The steps before it, if any, are in the column's Logs; press Destroy again once the cause is fixed.",
                [new("Error", [new ConfirmationRow(error)])]),
            lifetime.Token);

    // "Reset vars": rewrites the env files of the worktrees and containers, then reads the column again.
    // An error stays in the activity line: the reread would cover it with "ready".
    private static async Task RepairEnvAsync(EnvironmentViewModel environment, EnvironmentController controller, CancellationToken cancellationToken)
    {
        if (!environment.IsNotBusy)
        {
            environment.ActivityLine = "Reset vars not started: an action is in progress";
            return;
        }

        environment.BeginEnvironmentAction();
        try
        {
            environment.Report("reset vars: rewriting the env files of the worktrees and containers…");
            var configuration = ActiveConfiguration.Current;
            var error = await Task.Run(
                () => Soffritto.Core.Docker.DockerEnvironmentProvisioner.RepairEnvAsync(
                    configuration,
                    environment.Number,
                    line => environment.Report($"reset vars: {line}"),
                    cancellationToken),
                cancellationToken).ConfigureAwait(false);
            if (error is not null)
            {
                environment.Report($"Reset vars failed: {error}");
                return;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            environment.Report($"Reset vars failed: {ex.Message}");
            return;
        }
        finally
        {
            environment.EndEnvironmentAction();
        }

        controller.Refresh(full: true);
    }

    private sealed record EnvironmentRuntime(EnvironmentController Controller, DevToolsController Tools, CancellationTokenSource Lifetime);

    /// <summary>The write actions in progress, one line per busy environment.</summary>
    public bool HasWriteInProgress(out string description)
    {
        var busy = Environments
            .Where(e => !e.IsNotBusy)
            .Select(e => $"Environment {e.Number}: {e.ActivityLine}")
            .ToList();

        description = string.Join("; ", busy);
        return busy.Count > 0;
    }

    // Environments with an action in progress are not read again: the session bails out on its own
    // while the gate is busy, and the action rereads when it finishes. PRs are read again even with
    // the panel closed: notifications must notice what is new. Updates are checked here too, at
    // startup and then at most every half hour (UpdatesViewModel).
    private void RefreshAll()
    {
        foreach (var runtime in runtimes.Values)
        {
            runtime.Controller.Refresh(full: true);
        }

        // With the integration off or unconfigured the read would only bring back its own error, into a
        // panel the top bar no longer opens.
        if (AzureDevOpsAccess.IsAvailable)
        {
            _ = PullRequests.RefreshAsync();
        }

        _ = UpdatesViewModel.Current.CheckAutomaticallyAsync();
    }

    // Only the app rereads on its own: the VSIX stays on manual refresh.
    private async Task RefreshPeriodicallyAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(5), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            UiThread.Run(RefreshAll);
        }
    }

    private void RequestScan() => scanRequested.Release();

    // The state of Kestrel, dev server and app also changes outside the app (a console closed by
    // hand, a debug session started from Visual Studio): the toolbar catches up every few seconds.
    // It is a local read of the processes; it does not touch git, the database or the network.
    private async Task ScanProcessesAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var apiProcesses = ActiveConfiguration.Current.Repositories.OfType<Soffritto.Core.Configuration.BackendConfiguration>().Select(b => b.ApiProcess).ToList();
                var scan = await Task.Run(() => ProcessTable.Read(apiProcesses), cancellationToken).ConfigureAwait(false);

                // The containers of Docker environments: a docker ps read filtered on the data folder
                // label, only if there is at least one Docker environment.
                var docker = ActiveConfiguration.Current.DockerEnvironments.Any()
                    ? await Soffritto.Core.Docker.DockerStatusReader.ReadAsync(cancellationToken).ConfigureAwait(false)
                    : null;

                // Readiness of db, api and web of the running containers: login and short HTTP requests,
                // in parallel for all columns, before recomputing the cards on the UI thread.
                if (docker is { IsReachable: true })
                {
                    var tools = new List<DevToolsController>();
                    UiThread.Run(() => tools.AddRange(runtimes.Values.Select(r => r.Tools)));
                    await Task.WhenAll(tools.Select(t => t.ProbeAsync(docker, cancellationToken))).ConfigureAwait(false);
                }

                UiThread.Run(() =>
                {
                    foreach (var runtime in runtimes.Values)
                    {
                        runtime.Tools.Apply(scan, docker);
                    }
                });
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                // WMI unavailable for one round: the bar stays as it was and the next round tries again.
            }

            try
            {
                await scanRequested.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void BeginOperation() => Interlocked.Increment(ref activeOperations);

    private void EndOperation() => Interlocked.Decrement(ref activeOperations);
}
