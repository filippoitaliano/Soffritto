using System.Windows.Input;
using Soffritto.Desktop.Infrastructure;
using Soffritto.Presentation;

namespace Soffritto.Desktop.ViewModels;

public enum UpdateState
{
    Unavailable,
    NotChecked,
    UpToDate,
    Checking,
    Downloading,
    Ready,
    Failed,
}

/// <summary>
/// App updates, for the header indicator next to Perf and the Updates panel. The global refresh
/// checks for them, at most every <see cref="AutomaticInterval"/>; “Check now” checks right away.
/// A new release is downloaded as soon as it is found and installs when the app closes, or at
/// once with “Restart and update”. A single instance: the Ctrl+D demo shows the real state too.
/// </summary>
public sealed class UpdatesViewModel : ObservableObject
{
    // The GitHub API without a token allows 60 requests an hour per IP, shared with the whole office network.
    private static readonly TimeSpan AutomaticInterval = TimeSpan.FromMinutes(30);

    private UpdateState state;
    private string? latest;
    private DateTime? lastCheck;
    private int progress;
    private string? error;
    private string notice = string.Empty;

    private UpdatesViewModel()
    {
        state = Installation.CanUpdate ? UpdateState.NotChecked : UpdateState.Unavailable;
        CheckCommand = new AsyncCommand(() => CheckAsync(automatic: false));
        RestartCommand = new RelayCommand(_ => Notice = Restart?.Invoke() ?? string.Empty);
        OpenReleaseCommand = new RelayCommand(_ =>
        {
            if (Installation.ReleasePage(latest) is { } page)
            {
                Browser.Open(page);
            }
        });
    }

    public static UpdatesViewModel Current { get; } = new();

    /// <summary>Closes the app to install: returns why it cannot do it now, null when it is closing.</summary>
    public Func<string?>? Restart { get; set; }

    public ICommand CheckCommand { get; }

    public ICommand RestartCommand { get; }

    public ICommand OpenReleaseCommand { get; }

    public UpdateState State
    {
        get => state;
        private set
        {
            if (SetProperty(ref state, value))
            {
                Refresh();
            }
        }
    }

    public string InstalledVersion { get; } =
        $"v{Installation.InstalledVersion ?? System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "?"}";

    public string LatestVersion => latest is null ? "—" : $"v{latest}";

    public string LastCheck => lastCheck switch
    {
        null => "not yet",
        { } at when at.Date == DateTime.Today => $"today {at:HH:mm}",
        { } at => $"{at:d MMM HH:mm}",
    };

    public int Progress
    {
        get => progress;
        private set
        {
            if (SetProperty(ref progress, value))
            {
                OnPropertyChanged(nameof(StatusLine));
            }
        }
    }

    public string StatusLine => state switch
    {
        UpdateState.Unavailable => Installation.IsInstalled
            ? "The package does not name a release to update from."
            : "Development build: updates reach only the app installed with Setup.exe.",
        UpdateState.NotChecked => "Not checked yet.",
        UpdateState.Checking => "Looking for a new release…",
        UpdateState.Downloading => $"Downloading v{latest}… {progress}%",
        UpdateState.Ready => $"v{latest} is ready: it installs when you close the app.",
        UpdateState.Failed => $"Check failed: {error}",
        _ => "Up to date.",
    };

    /// <summary>Why “Restart and update” did not close the app.</summary>
    public string Notice
    {
        get => notice;
        private set
        {
            if (SetProperty(ref notice, value))
            {
                OnPropertyChanged(nameof(NoticeVisibility));
            }
        }
    }

    public string NoticeVisibility => notice.Length > 0 ? "Visible" : "Collapsed";

    public bool IsBusy => state is UpdateState.Checking or UpdateState.Downloading;

    public bool CanCheck => state is not (UpdateState.Unavailable or UpdateState.Checking or UpdateState.Downloading);

    public string ProgressVisibility => state == UpdateState.Downloading ? "Visible" : "Collapsed";

    public string ReadyVisibility => state == UpdateState.Ready ? "Visible" : "Collapsed";

    public string ReleaseVisibility => Installation.UpdateRepository is null ? "Collapsed" : "Visible";

    /// <summary>
    /// The dot next to the version: green while the app updates itself and nothing is waiting,
    /// orange with a version ready to install, red when the check fails, grey only in builds
    /// that do not update. While checking or downloading the dot pulses light blue (IsBusy).
    /// </summary>
    public string Color => state switch
    {
        UpdateState.Unavailable => StatusBadge.OffColor,
        UpdateState.Checking or UpdateState.Downloading => StatusBadge.InfoColor,
        UpdateState.Ready => StatusBadge.WarningColor,
        UpdateState.Failed => StatusBadge.ErrorColor,
        _ => StatusBadge.OkColor,
    };

    /// <summary>The global refresh: checks only if the last check is old enough.</summary>
    public Task CheckAutomaticallyAsync() => CheckAsync(automatic: true);

    private async Task CheckAsync(bool automatic)
    {
        if (!CanCheck || (automatic && lastCheck is { } last && DateTime.Now - last < AutomaticInterval))
        {
            return;
        }

        Notice = string.Empty;
        State = UpdateState.Checking;
        try
        {
            var ready = await Installation.CheckAndDownloadAsync(
                version => UiThread.Run(() =>
                {
                    latest = version;
                    Progress = 0;
                    State = UpdateState.Downloading;
                }),
                percent => UiThread.Run(() => Progress = percent));

            latest = ready ?? Installation.InstalledVersion;
            State = ready is null ? UpdateState.UpToDate : UpdateState.Ready;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            State = Installation.PendingVersion is null ? UpdateState.Failed : UpdateState.Ready;
        }
        finally
        {
            lastCheck = DateTime.Now;
            OnPropertyChanged(nameof(LastCheck));
        }
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(StatusLine));
        OnPropertyChanged(nameof(LatestVersion));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanCheck));
        OnPropertyChanged(nameof(ProgressVisibility));
        OnPropertyChanged(nameof(ReadyVisibility));
        OnPropertyChanged(nameof(Color));
    }
}
