using System.Windows.Input;
using Soffritto.Desktop.Infrastructure;
using Soffritto.Presentation;

namespace Soffritto.Desktop.ViewModels;

/// <summary>An extra command on the card: its name, what it runs, and the action.</summary>
public sealed record ExtraCommandItem(string Text, string ToolTip, ICommand Command);

/// <summary>A service's tools, next to its name on its card: open, status, start, stop.</summary>
public sealed class ToolGroupViewModel : ObservableObject
{
    private string stateColor = ConsoleServices.ColorOf(ServiceState.Stopped);
    private string stateToolTip = string.Empty;
    private bool canStop;
    private bool toggleEnabled;
    private IconName toggleIcon = IconName.Play;
    private string toggleToolTip = string.Empty;
    private bool sideEnabled;
    private string sideToolTip = string.Empty;
    private bool available = true;

    public ToolGroupViewModel(string openText, string openToolTip)
    {
        OpenText = openText;
        OpenToolTip = openToolTip;

        // A single button: stops whatever is running, otherwise starts.
        ToggleCommand = new AsyncCommand(() =>
        {
            (canStop ? StopCommand : StartCommand)?.Execute(null);
            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// False when the repository's folder is not there (<see cref="ViewBuilder.FolderMissing"/>): every tool of
    /// the group runs inside that folder, so no button of the group is shown.
    /// </summary>
    public bool Available
    {
        get => available;
        set
        {
            if (SetProperty(ref available, value))
            {
                OnPropertyChanged(nameof(OpenVisibility));
                OnPropertyChanged(nameof(ToggleVisibility));
                OnPropertyChanged(nameof(SetupVisibility));
                OnPropertyChanged(nameof(ExtraButtonVisibility));
                OnPropertyChanged(nameof(ExtraMenuVisibility));
                OnPropertyChanged(nameof(SideIconVisibility));
                OnPropertyChanged(nameof(SideTextVisibility));
            }
        }
    }

    public string OpenText { get; }

    public string OpenToolTip { get; }

    public ICommand? OpenCommand { get; set; }

    public ICommand? StartCommand { get; set; }

    public ICommand? StopCommand { get; set; }

    /// <summary>False for repositories that start nothing (generic ones): there is no start/stop button.</summary>
    public bool HasToggle { get; set; } = true;

    public string ToggleVisibility => Available && HasToggle ? "Visible" : "Collapsed";

    /// <summary>The repository's setup command (e.g. installing its dependencies): the button is there only when it is set.</summary>
    public ICommand? SetupCommand { get; set; }

    public string SetupToolTip { get; set; } = string.Empty;

    public string SetupVisibility => Available && SetupCommand is not null ? "Visible" : "Collapsed";

    /// <summary>
    /// The repository's extra commands (e.g. tests, a code generator): one has a button with its name;
    /// several share a button that opens their menu, because the card's header has no room for a row of names.
    /// </summary>
    public IReadOnlyList<ExtraCommandItem> ExtraCommands { get; set; } = [];

    public ExtraCommandItem? SingleExtraCommand => ExtraCommands is [var only] ? only : null;

    public string ExtraMenuToolTip => $"Commands: {string.Join(", ", ExtraCommands.Select(e => e.Text))}";

    public string ExtraButtonVisibility => Available && ExtraCommands.Count == 1 ? "Visible" : "Collapsed";

    public string ExtraMenuVisibility => Available && ExtraCommands.Count > 1 ? "Visible" : "Collapsed";

    /// <summary>
    /// An extra action (localhost in the frontend, the Metro bundler in the app): the button is there only
    /// when it is set, as an icon with <see cref="SideIcon"/> or as text with <see cref="SideText"/>.
    /// </summary>
    public ICommand? SideCommand { get; set; }

    public IconName SideIcon { get; set; }

    public string SideText { get; set; } = string.Empty;

    public string OpenVisibility => Available ? "Visible" : "Collapsed";

    public string SideIconVisibility => Available && SideCommand is not null && SideText.Length == 0 ? "Visible" : "Collapsed";

    public string SideTextVisibility => Available && SideCommand is not null && SideText.Length > 0 ? "Visible" : "Collapsed";

    public bool SideEnabled { get => sideEnabled; private set => SetProperty(ref sideEnabled, value); }

    public string SideToolTip { get => sideToolTip; private set => SetProperty(ref sideToolTip, value); }

    public void SetSide(bool enabled, string toolTip)
    {
        SideEnabled = enabled;
        SideToolTip = toolTip;
    }

    public string StateColor { get => stateColor; private set => SetProperty(ref stateColor, value); }

    public string StateToolTip { get => stateToolTip; private set => SetProperty(ref stateToolTip, value); }

    public ICommand ToggleCommand { get; }

    public bool ToggleEnabled { get => toggleEnabled; private set => SetProperty(ref toggleEnabled, value); }

    public IconName ToggleIcon { get => toggleIcon; private set => SetProperty(ref toggleIcon, value); }

    public string ToggleToolTip { get => toggleToolTip; private set => SetProperty(ref toggleToolTip, value); }

    /// <summary>The button now stops: it is red, so whatever is running stands out at a glance.</summary>
    public bool IsStop { get => canStop; private set => SetProperty(ref canStop, value); }

    /// <summary>The start/stop button: stops if something is running, otherwise starts if allowed.</summary>
    public void SetActions(bool canStart, bool canStop, string startToolTip, string? stopToolTip = null)
    {
        IsStop = canStop;
        ToggleEnabled = canStop || canStart;
        ToggleIcon = canStop ? IconName.Stop : IconName.Play;
        ToggleToolTip = canStop ? stopToolTip ?? "Stop (closes the console and all child processes)" : startToolTip;
    }

    public void SetState(ServiceState state, string name)
    {
        StateColor = ConsoleServices.ColorOf(state);
        StateToolTip = $"{name}: {ConsoleServices.Describe(state)}";
    }

    /// <summary>Status with a ready-made tooltip (the tunnel host also says where it got it from).</summary>
    public void SetDescribedState(ServiceState state, string toolTip)
    {
        StateColor = ConsoleServices.ColorOf(state);
        StateToolTip = toolTip;
    }
}
