using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Soffritto.Core.Configuration;
using Soffritto.Desktop.Infrastructure;
using Soffritto.Desktop.ViewModels;

namespace Soffritto.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel viewModel;
    private readonly WindowsNotifier notifier;
    private readonly AppSettings settings = AppSettings.Current;
    private DemoViewModel? demo;
    private readonly bool hasConfiguration;
    private SnipShortcutHook? snipHook;
    private bool exiting;

    // With the default background the color comes from the theme (Theme.ChromeBackdrop): light grey by day, dark at night.
    private readonly SolidColorBrush chrome = new(Color.FromRgb(0xBC, 0xBD, 0xBB));

    /// <param name="setupNotice">What happened to the configuration at startup (import, errors): the setup reports it.</param>
    /// <param name="openSetup">No usable configuration: the setup opens right away and cannot be closed.</param>
    /// <param name="firstRun">First opening after Setup.exe: the setup opens on the Components tab.</param>
    public MainWindow(MainViewModel viewModel, string? setupNotice, bool openSetup, bool firstRun = false)
    {
        this.viewModel = viewModel;
        hasConfiguration = !openSetup;
        DataContext = viewModel;
        InitializeComponent();
        // The title bar follows the backdrop during the fade too: the animated brush
        // raises Changed on every frame.
        chrome.Changed += (_, _) => TitleBar.SetCaption(this, CaptionColor());
        foreach (var veil in (Border[])[PanelVeil, SetupBackdrop, MeetingBackdrop])
        {
            foreach (var property in (DependencyProperty[])[OpacityProperty, VisibilityProperty])
            {
                DependencyPropertyDescriptor.FromProperty(property, typeof(Border))
                    .AddValueChanged(veil, (_, _) => TitleBar.SetCaption(this, CaptionColor()));
            }
        }

        Overlay.HeaderBackground = chrome;
        // The frame around the top bar and the stage continues the title bar.
        Background = chrome;
        foreach (var surface in (FramePanel[])[Bar, Stage, PullRequests.Page, Notifications.Page, Tomato.Page, Docker.Page, Updates.Page, Setup.Page, Meeting.Page])
        {
            surface.Frame = chrome;
        }

        Scenery.AppearanceChanged += () =>
        {
            AnimateChrome();
            ThemeManager.SetSceneryDark(Scenery.IsDark);
        };
        ThemeManager.Changed += AnimateChrome;
        ThemeManager.Start();
        chrome.Color = ChromeTarget();
        Setup.CanClose = hasConfiguration;
        Setup.CloseRequested += () => CloseFrom(Setup, HideSetup);
        PullRequests.DataContext = viewModel.PullRequests;
        Notifications.DataContext = viewModel.Notifications;
        Meeting.DataContext = viewModel.Meeting;
        Meeting.CloseRequested += () => CloseFrom(Meeting, HideMeeting);

        // The kitten and Windows listen to notifications each on their own: the kitten speaks them only
        // when visible, Windows even with the window hidden.
        Cat.NewMessages = viewModel.Notifications.Listen();
        viewModel.Notifications.Opened += ShowInPullRequests;
        notifier = new WindowsNotifier(this, viewModel.WindowTitle, viewModel.Notifications);
        notifier.ExitRequested += Exit;
        notifier.NotificationOpened += () =>
        {
            notifier.BringToFront();
            ShowNotifications();
        };

        SourceInitialized += (_, _) => TitleBar.Apply(this, CaptionColor());
        Loaded += (_, _) =>
        {
            // WindowState="Maximized" in the XAML is sometimes ignored at startup (the window
            // starts normal or minimized): it is reapplied once the window has loaded.
            WindowState = WindowState.Maximized;
            viewModel.Start();
            notifier.Start();

            // Win+Shift+S: the kitten, if visible, waves at whoever takes the screenshot. The hook
            // callback must return to Windows right away: the wave starts on the next round.
            snipHook = new SnipShortcutHook();
            snipHook.Pressed += () => Dispatcher.BeginInvoke(Cat.Wave);

            // The kitten and the scenery measure the window when turned on: they are applied once layout is done.
            ApplySettings();
            settings.PropertyChanged += OnSettingsChanged;

            if (openSetup || setupNotice is not null || firstRun)
            {
                ShowSetup(setupNotice);
                if (firstRun)
                {
                    Setup.ShowComponents();
                }
            }
        };
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            settings.PropertyChanged -= OnSettingsChanged;
            snipHook?.Dispose();
            notifier.Dispose();
        };
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseDown += OnPreviewMouseDown;
        PullRequests.CloseRequested += HidePullRequests;
        Notifications.CloseRequested += HideNotifications;
        Docker.CloseRequested += HideDocker;
        Updates.CloseRequested += HideUpdates;
        Tomato.CloseRequested += HideTomato;
        AddHandler(PanelShell.DockRequestedEvent, new RoutedEventHandler(OnDockRequested));
        Floating.MinimizeRequested += Minimize;
        SetupHost.MinimizeRequested += Minimize;
        MeetingHost.MinimizeRequested += Minimize;
        Floating.RestoreRequested += Restore;
    }

    // The header's “+”: the creation pane reloads number and branches every time it opens.
    private void OpenDocker_Click(object sender, RoutedEventArgs e)
    {
        if (demo is not null)
        {
            return;
        }

        if (IsOpen(Docker))
        {
            HideDocker();
            return;
        }

        // Coming back from the small square keeps what was typed.
        if (FloatingHost.GetIsMini(Docker))
        {
            Restore(Docker);
            return;
        }

        ParkOthers(Docker);
        ShowFloating(Docker);
        _ = viewModel.Docker.OpenCreateAsync();
    }

    private void HideDocker() => HideFloating(Docker);

    // The indicator next to Perf opens and closes the Updates pane.
    private void OpenUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (IsOpen(Updates))
        {
            HideUpdates();
            return;
        }

        ParkOthers(Updates);
        ShowFloating(Updates);
    }

    private void HideUpdates() => HideFloating(Updates);

    // Light in the light theme and dark in the dark one, also over a scenery: its colour is dark, so
    // by day it only tints the grey.
    private Color ChromeTarget()
    {
        var grey = (Color)FindResource("Theme.ChromeBackdrop");
        if (Scenery.ChromeColor is not { } scene)
        {
            return grey;
        }

        return ThemeManager.IsDark ? scene : Mix(grey, scene, 0.12);

        static Color Mix(Color from, Color to, double share) => Color.FromRgb(
            (byte)(from.R + ((to.R - from.R) * share)),
            (byte)(from.G + ((to.G - from.G) * share)),
            (byte)(from.B + ((to.B - from.B) * share)));
    }

    // The veils behind the panels stop at the client area: Windows draws the title bar, so it takes the
    // frame's colour with the same veils laid over it, at every step of their fade.
    private Color CaptionColor()
    {
        var color = chrome.Color;
        foreach (var veil in (Border[])[PanelVeil, SetupBackdrop, MeetingBackdrop])
        {
            if (veil.Visibility == Visibility.Visible && veil.Background is SolidColorBrush { Color: var over })
            {
                var share = over.A / 255.0 * veil.Opacity;
                color = Color.FromRgb(Mix(color.R, over.R, share), Mix(color.G, over.G, share), Mix(color.B, over.B, share));
            }
        }

        return color;

        static byte Mix(byte from, byte to, double share) => (byte)Math.Round(from + ((to - from) * share));
    }

    private void AnimateChrome() => chrome.BeginAnimation(
        SolidColorBrush.ColorProperty,
        new ColorAnimation(ChromeTarget(), TimeSpan.FromMilliseconds(450))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut },
        });

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e) => ApplySettings();

    // Shortcuts and setup preferences write the settings; here what is on screen catches up.
    private void ApplySettings()
    {
        if (settings.ShowCat != Cat.IsActive)
        {
            Cat.Toggle();
        }

        Scenery.SetRotation(settings.Sceneries);
        if (settings.ShowScenery != Scenery.IsActive)
        {
            Scenery.Toggle();
        }

        if (settings.IsDemo != (demo is not null))
        {
            ToggleDemo();
        }

        ApplyTopBarButtons();
    }

    // The “Pomodoro” button follows its preference; “Notifications”, “Pull request” and “Story points”
    // follow the configuration (WorkItemPanelsVisibility, bound in the XAML). With none of them left, the
    // whole group goes away together with its handle and the dotted separator that comes after it.
    private void ApplyTopBarButtons()
    {
        if (!settings.ShowTomato)
        {
            HideTomato();
        }

        TomatoButton.Visibility = settings.ShowTomato ? Visibility.Visible : Visibility.Collapsed;
        var anyButton = settings.ShowTomato || NotificationsButton.Visibility == Visibility.Visible;
        TopBarLeftBox.Visibility = anyButton ? Visibility.Visible : Visibility.Collapsed;
        TopBarLeadSeparator.Visibility = anyButton ? Visibility.Visible : Visibility.Collapsed;
    }

    public void BringToFront() => notifier.BringToFront();

    /// <summary>The setup saved a new configuration: the exe must be reopened.</summary>
    public event Action? RestartRequested;

    /// <summary>Closes like “Exit” (with confirmation if a write is in progress). False if the user cancelled.</summary>
    public bool ExitForRestart()
    {
        Exit();
        return !IsVisible;
    }

    private void OpenSetup_Click(object sender, RoutedEventArgs e)
    {
        if (FloatingHost.GetIsMini(Setup))
        {
            RestoreSetup();
            return;
        }

        // Already open in the column: opening it again would throw away its unsaved changes.
        if (docked == Setup)
        {
            return;
        }

        ShowSetup(null);
    }

    // The setup has a host of its own, with the veil that blocks the window: as a small square it moves to
    // the other panels' one, and here it goes back, with the unsaved changes it had.
    private void RestoreSetup()
    {
        if (wantsDock.Contains(Setup) && docked is null)
        {
            ParkOthers(Setup);
            Dock(Setup);
            return;
        }

        var opacity = Setup.Opacity;
        Floating.Restore(Setup);
        Floating.Children.Remove(Setup);
        SetupHost.Children.Add(Setup);
        RestoreSetupBackdrop(opacity);
    }

    private void RestoreSetupBackdrop(double opacity = 0)
    {
        SetupBackdrop.Visibility = Visibility.Visible;
        SetupBackdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        Appear(Setup, opacity);
    }

    // Every opening starts again from the active configuration, or from config.json if it has changed since
    // the app read it (an import from the MCP server, a Save whose restart was postponed): anything unsaved is lost.
    private void ShowSetup(string? notice)
    {
        var saved = settings.IsDemo ? null : ConfigurationFiles.TryLoad(out _);
        var restartNeeded = saved is not null && ConfigurationFiles.SettingsOf(saved) != ConfigurationFiles.SettingsOf(ActiveConfiguration.Current);
        if (restartNeeded)
        {
            notice ??= "config.json has changed since the app started: these are its values. Save restarts the app with them.";
        }

        Setup.DataContext = new SetupViewModel(restartNeeded ? saved! : ActiveConfiguration.Current, notice, () =>
        {
            // A restart halfway through “Align seed” or a creation would leave containers and worktrees half done.
            if (viewModel.Docker.IsWorking)
            {
                return "a Docker operation is in progress (Align seed, environment creation or tunnel pool): the app won't restart now; when it's done, press Save again";
            }

            RestartRequested?.Invoke();
            return null;
        }, restartNeeded)
        {
            Pool = viewModel.Docker,
        };
        FloatingHost.Reset(Setup);
        SetupBackdrop.Visibility = Visibility.Visible;
        SetupBackdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
    }

    private void HideSetup()
    {
        if (!hasConfiguration)
        {
            return;
        }

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
        fade.Completed += (_, _) =>
        {
            SetupBackdrop.Visibility = Visibility.Collapsed;
            SetupBackdrop.BeginAnimation(OpacityProperty, null);
            Setup.DataContext = null;
        };

        SetupBackdrop.BeginAnimation(OpacityProperty, fade);
    }

    // Closing the meeting only hides it: reopening it brings back the turn and the timer.
    // The meeting theme is changed inside the meeting, but every opening starts from the app's theme.
    private void OpenMeeting_Click(object sender, RoutedEventArgs e)
    {
        if (FloatingHost.GetIsMini(Meeting))
        {
            RestoreMeeting();
            return;
        }

        if (docked == Meeting)
        {
            CloseFrom(Meeting, HideMeeting);
            return;
        }

        (demo?.Meeting ?? viewModel.Meeting).IsLight = !ThemeManager.IsDark;
        ParkOthers(Meeting);
        FloatingHost.Reset(Meeting);
        MeetingBackdrop.Visibility = Visibility.Visible;
        MeetingBackdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
    }

    // Like the setup: the meeting has a host of its own, with the veil that blocks the window. As a small
    // square it moves to the other panels' one, and here it goes back, with the meeting it was showing.
    private void RestoreMeeting()
    {
        if (wantsDock.Contains(Meeting) && docked is null)
        {
            ParkOthers(Meeting);
            Dock(Meeting);
            return;
        }

        var opacity = Meeting.Opacity;
        Floating.Restore(Meeting);
        Floating.Children.Remove(Meeting);
        MeetingHost.Children.Add(Meeting);
        RestoreMeetingBackdrop(opacity);
    }

    private void RestoreMeetingBackdrop(double opacity = 0)
    {
        MeetingBackdrop.Visibility = Visibility.Visible;
        MeetingBackdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        Appear(Meeting, opacity);
    }

    private void HideMeeting()
    {
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
        fade.Completed += (_, _) =>
        {
            MeetingBackdrop.Visibility = Visibility.Collapsed;
            MeetingBackdrop.BeginAnimation(OpacityProperty, null);
        };

        MeetingBackdrop.BeginAnimation(OpacityProperty, fade);
    }

    // The menu item opens and closes the panel. The global refresh reads the PRs: opening it is
    // instant.
    private void OpenPullRequests_Click(object sender, RoutedEventArgs e)
    {
        if (IsOpen(PullRequests))
        {
            HidePullRequests();
            return;
        }

        ParkOthers(PullRequests);
        ShowPullRequests();
    }

    private void OpenNotifications_Click(object sender, RoutedEventArgs e)
    {
        if (IsOpen(Notifications))
        {
            HideNotifications();
            return;
        }

        ShowNotifications();
    }

    private void ShowNotifications()
    {
        if (IsOpen(Notifications))
        {
            return;
        }

        ParkOthers(Notifications);
        ShowFloating(Notifications);
    }

    private void HideNotifications() => HideFloating(Notifications);

    // The card is looked up in the set being viewed (real or demo). Scrolling waits for
    // layout: the panel and the body of the card just expanded are not measured yet.
    private void ShowInPullRequests(PullRequestNotification notification)
    {
        ParkOthers(PullRequests);
        if (!IsOpen(PullRequests))
        {
            ShowPullRequests();
        }

        var group = (demo?.PullRequests ?? viewModel.PullRequests).Highlight(notification.PullRequestId);
        if (group is not null)
        {
            Dispatcher.BeginInvoke(() => PullRequests.Reveal(group), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void ShowPullRequests() => ShowFloating(PullRequests);

    private bool tomatoOpen;

    // Never narrower than this: below it the panels' content starts to break up.
    private const double DockMinWidth = 420;

    // The panel sharing the row with the columns, and the width the handle left the column at.
    private FrameworkElement? docked;
    private double dockWidth = 620;

    // The panels last seen in the column: reopening one puts it back there, when the column is free.
    private readonly HashSet<FrameworkElement> wantsDock = [];

    private void OpenTomato_Click(object sender, RoutedEventArgs e) => ToggleTomato();

    private void ToggleTomato()
    {
        if (tomatoOpen)
        {
            HideTomato();
            return;
        }

        ParkOthers(Tomato);
        tomatoOpen = true;
        Tomato.IsHitTestVisible = true;
        Tomato.EnsurePage();
        ShowFloating(Tomato);
    }

    // Reduced to a small square a panel is no longer the open one: the others open and close, a click
    // outside and Esc leave it there. The Pomodoro stays Visible when closed too (HideTomato).
    private bool IsOpen(FrameworkElement panel) => panel == Tomato
        ? tomatoOpen
        : panel.Visibility == Visibility.Visible && !FloatingHost.GetIsMini(panel);

    private void Minimize(FrameworkElement panel)
    {
        if (panel.IsKeyboardFocusWithin)
        {
            Keyboard.Focus(this);
        }

        // Another panel may be open under the setup: its veil stays.
        if (panel == Setup)
        {
            SetupBackdrop.Visibility = Visibility.Collapsed;
            SetupBackdrop.BeginAnimation(OpacityProperty, null);
            SetupHost.Children.Remove(Setup);
            Floating.Children.Add(Setup);
            Floating.Minimize(Setup);
            return;
        }

        if (panel == Meeting)
        {
            MeetingBackdrop.Visibility = Visibility.Collapsed;
            MeetingBackdrop.BeginAnimation(OpacityProperty, null);
            MeetingHost.Children.Remove(Meeting);
            Floating.Children.Add(Meeting);
            Floating.Minimize(Meeting);
            return;
        }

        if (panel == Tomato)
        {
            tomatoOpen = false;
        }

        Floating.Minimize(panel);
        FadeVeil(0);
    }

    private void Restore(FrameworkElement panel)
    {
        if (panel == Tomato)
        {
            ToggleTomato();
            return;
        }

        if (panel == Setup)
        {
            RestoreSetup();
            return;
        }

        if (panel == Meeting)
        {
            RestoreMeeting();
            return;
        }

        ParkOthers(panel);
        ShowFloating(panel);
    }

    // The Pomodoro is not hidden like the other panels: with Collapsed, Chromium treats the
    // page as hidden and after a few minutes throttles its timers, so the alarm could ring
    // late. It stays visible but transparent and not clickable, and focus goes back to the window
    // so the keyboard does not end up in a page nobody can see.
    private void HideTomato()
    {
        if (!tomatoOpen)
        {
            return;
        }

        var wasDocked = LeaveColumn(Tomato);
        tomatoOpen = false;
        Tomato.IsHitTestVisible = false;
        if (Tomato.IsKeyboardFocusWithin)
        {
            Keyboard.Focus(this);
        }

        // Out of the column it is back at the centre of the window: fading there would make it flash.
        Tomato.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(wasDocked ? 0 : 120)));
        if (!wasDocked)
        {
            FadeVeil(0);
        }
    }

    private void HidePullRequests() => HideFloating(PullRequests);

    // Floating panels open in the centre at their initial place and size, with a slight scale, and
    // fade out: enough to feel smooth, not so much that you wait.
    // The three modes of a panel are floating, small square and docked: the dock button asks for the third
    // one, and asks to leave it when the panel is already in the column on the right.
    private void OnDockRequested(object sender, RoutedEventArgs e)
    {
        if (PanelOf(e.OriginalSource) is not { } panel)
        {
            return;
        }

        e.Handled = true;

        if (docked == panel)
        {
            wantsDock.Remove(panel);
            Undock(reopen: true);
            return;
        }

        Dock(panel);
    }

    // From the shell that raised the event up to the panel the window knows: every panel is a UserControl.
    private static FrameworkElement? PanelOf(object source)
    {
        var node = source as DependencyObject;
        while (node is not null and not UserControl)
        {
            node = VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node);
        }

        return node as FrameworkElement;
    }

    /// <summary>Moves a panel into the window's right-hand column, where it shares the row with the columns.</summary>
    private void Dock(FrameworkElement panel)
    {
        // One panel at a time in the column: the one already there is never closed, it goes to a small
        // square, from where a click brings it back with everything it was holding.
        if (docked is not null and var leaving)
        {
            Undock(reopen: false);

            // Undock leaves it hidden, ready to close: the small square has to be visible instead.
            leaving.Visibility = Visibility.Visible;
            leaving.Opacity = 1;
            Minimize(leaving);
        }

        wantsDock.Add(panel);
        TakeFromItsHost(panel);

        panel.Width = double.NaN;
        panel.Height = double.NaN;
        panel.HorizontalAlignment = HorizontalAlignment.Stretch;
        panel.VerticalAlignment = VerticalAlignment.Stretch;
        panel.Visibility = Visibility.Visible;
        panel.BeginAnimation(OpacityProperty, null);
        panel.Opacity = 1;
        PanelShell.SetIsDocked(panel, true);

        DockArea.Children.Add(panel);

        // The handle takes the place of the stage's right margin, so the gap between stage and panel
        // stays the window's 8 px instead of 8 plus the handle.
        Stage.Margin = new Thickness(8, 8, 0, 8);

        // A panel that declares its own MinWidth (the meeting) must not spill out of the column.
        var minimum = Math.Max(DockMinWidth, panel.MinWidth);
        DockColumn.MinWidth = minimum;
        DockColumn.Width = new GridLength(Math.Max(dockWidth, minimum));
        DockHandle.Visibility = Visibility.Visible;
        docked = panel;
    }

    /// <summary>Takes the docked panel out of the column: with reopen it goes back to floating, otherwise it closes.</summary>
    private void Undock(bool reopen)
    {
        if (docked is not { } panel)
        {
            return;
        }

        // The width the handle left it at, so the next panel opens in the same column.
        if (DockColumn.ActualWidth > 0)
        {
            dockWidth = DockColumn.ActualWidth;
        }

        DockArea.Children.Remove(panel);
        PanelShell.SetIsDocked(panel, false);
        Stage.Margin = new Thickness(8);
        DockHandle.Visibility = Visibility.Collapsed;
        DockColumn.MinWidth = 0;
        DockColumn.Width = new GridLength(0);
        docked = null;

        if (panel == Setup)
        {
            SetupHost.Children.Add(Setup);

            if (reopen)
            {
                RestoreSetupBackdrop();
            }

            return;
        }

        if (panel == Meeting)
        {
            MeetingHost.Children.Add(Meeting);

            if (reopen)
            {
                RestoreMeetingBackdrop();
            }
            else
            {
                HideMeeting();
            }

            return;
        }

        // Never the Pomodoro: hidden, its timer would be throttled (HideTomato).
        if (panel != Tomato)
        {
            panel.Visibility = Visibility.Collapsed;
        }

        Floating.Children.Add(panel);

        if (reopen)
        {
            ShowFloating(panel);
        }
    }

    /// <summary>
    /// Makes room for the panel that is opening: every other open panel goes to a small square instead of
    /// closing, so nothing it holds is lost — what was typed in the Docker pane, the Pomodoro's running timer.
    /// The one in the column stays where it is: the column and the floating place are two different seats.
    /// </summary>
    private void ParkOthers(FrameworkElement opening)
    {
        foreach (var panel in (FrameworkElement[])[PullRequests, Notifications, Tomato, Docker, Updates])
        {
            if (panel != opening && panel != docked && IsOpen(panel))
            {
                Minimize(panel);
            }
        }
    }

    /// <summary>Open and floating: the docked panel is open too, but a click outside must not close it.</summary>
    private bool IsFloatingOpen(FrameworkElement panel) => IsOpen(panel) && docked != panel;

    // Closing the setup or the meeting from the column: there is no veil of theirs to fade out.
    private void CloseFrom(FrameworkElement panel, Action close)
    {
        if (!LeaveColumn(panel))
        {
            close();
        }
    }

    // A panel closed from the column frees it, whatever closes it (X, Esc, its button), and opens floating
    // the next time. False when the panel is not there.
    private bool LeaveColumn(FrameworkElement panel)
    {
        if (docked != panel)
        {
            return false;
        }

        wantsDock.Remove(panel);
        Undock(reopen: false);
        return true;
    }

    // Wherever the panel is now (floating, small square, its own host), it leaves it without a trace.
    private void TakeFromItsHost(FrameworkElement panel)
    {
        if (FloatingHost.GetIsMini(panel))
        {
            Floating.Restore(panel);
        }

        if (panel == Setup)
        {
            SetupBackdrop.Visibility = Visibility.Collapsed;
            SetupBackdrop.BeginAnimation(OpacityProperty, null);
        }

        if (panel == Meeting)
        {
            MeetingBackdrop.Visibility = Visibility.Collapsed;
            MeetingBackdrop.BeginAnimation(OpacityProperty, null);
        }

        if (panel == Tomato)
        {
            tomatoOpen = true;
        }

        foreach (var host in (Panel[])[Floating, SetupHost, MeetingHost, DockArea])
        {
            if (host.Children.Contains(panel))
            {
                host.Children.Remove(panel);
            }
        }

        FadeVeil(0);
    }

    private void ShowFloating(FrameworkElement panel)
    {
        // It was in the column when it was last seen: it opens there again, unless someone else is there now.
        if (wantsDock.Contains(panel) && docked is null)
        {
            Dock(panel);
            return;
        }

        FadeVeil(1);
        var opacity = 0.0;
        if (FloatingHost.GetIsMini(panel))
        {
            // Back from the small square, to the place and size it had.
            opacity = panel.Opacity;
            Floating.Restore(panel);
        }
        else
        {
            FloatingHost.Reset(panel);
        }

        panel.Visibility = Visibility.Visible;
        Appear(panel, opacity);
    }

    private static void Appear(FrameworkElement panel, double opacity)
    {
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(180);
        var scale = new ScaleTransform();
        panel.RenderTransformOrigin = new Point(0.5, 0.5);
        panel.RenderTransform = scale;

        panel.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
    }

    // A panel already closed stays as it is: the fade would start from full opacity.
    private void HideFloating(FrameworkElement panel)
    {
        if (!IsOpen(panel) || LeaveColumn(panel))
        {
            return;
        }

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
        fade.Completed += (_, _) =>
        {
            panel.Visibility = Visibility.Collapsed;
            panel.BeginAnimation(OpacityProperty, null);
        };

        panel.BeginAnimation(OpacityProperty, fade);
        FadeVeil(0);
    }

    // Going from one panel to another closes the first and opens the second in the same click: the
    // second fade starts from where the veil is, so it does not blink.
    private void FadeVeil(double opacity)
        => PanelVeil.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(180)));

    // A click outside a panel just closes it: it does not reach what lies beneath, so
    // closing never triggers a card action by mistake. The button that opens it is excluded:
    // it closes the panel itself. The “Open in” menu is a popup, outside this window.
    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (SetupBackdrop.Visibility == Visibility.Visible || MeetingBackdrop.Visibility == Visibility.Visible)
        {
            return;
        }

        // The panels' buttons and the small squares always get through: they open their own and close the other.
        var onPanelButton = PullRequestsButton.IsMouseOver || NotificationsButton.IsMouseOver || TomatoButton.IsMouseOver || NewDockerButton.IsMouseOver || UpdatesButton.IsMouseOver || MeetingButton.IsMouseOver || Floating.IsMouseOverMini;

        // The “New Docker environment” pane does not close on an outside click: the creation must
        // stay visible while you look at the columns. X, Esc and the “+” close it.

        if (IsFloatingOpen(PullRequests) && !onPanelButton && !Contains(PullRequests, e))
        {
            HidePullRequests();
            e.Handled = true;
        }

        if (IsFloatingOpen(Notifications) && !onPanelButton && !Contains(Notifications, e))
        {
            HideNotifications();
            e.Handled = true;
        }

        if (IsFloatingOpen(Updates) && !onPanelButton && !Contains(Updates, e))
        {
            HideUpdates();
            e.Handled = true;
        }

        if (tomatoOpen && docked != Tomato && !onPanelButton && !Contains(Tomato, e))
        {
            HideTomato();
            e.Handled = true;
        }
    }

    private static bool Contains(FrameworkElement panel, MouseEventArgs e)
    {
        var point = e.GetPosition(panel);
        return point.X >= 0 && point.Y >= 0 && point.X <= panel.ActualWidth && point.Y <= panel.ActualHeight;
    }

    private void OpenPreview_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FrontendPreviewViewModel preview)
        {
            Overlay.Open(preview);
        }
    }

    // Built on click, like the panel's “Open in” menu: a ContextMenu is not in the visual tree and
    // would not inherit the card's DataContext.
    private void OpenExtraCommands_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: RepoCardViewModel { Tool: { } tool } } button)
        {
            return;
        }

        var itemStyle = (Style)FindResource("CardMenuItem");
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom, Style = (Style)FindResource("CardMenu") };
        foreach (var extra in tool.ExtraCommands)
        {
            menu.Items.Add(new MenuItem { Header = extra.Text, Command = extra.Command, ToolTip = extra.ToolTip, Style = itemStyle });
        }

        menu.IsOpen = true;
    }

    // Preview: the branch drop-down is a text box and the shortcut must work
    // even when it has focus.
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Esc closes the enlarged preview: so in Claude's browser it never reaches the page,
        // which gets it from the card.
        if (SetupBackdrop.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                HideSetup();
                e.Handled = true;
            }

            return;
        }

        if (MeetingBackdrop.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                HideMeeting();
                e.Handled = true;
            }

            return;
        }

        if (e.Key == Key.Escape && Overlay.IsOpen)
        {
            Overlay.Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && PanelForEsc() is { } panel)
        {
            if (panel == Tomato)
            {
                HideTomato();
            }
            else
            {
                HideFloating(panel);
            }

            e.Handled = true;
        }
        else if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.Control)
        {
            settings.ShowCat = !settings.ShowCat;
            e.Handled = true;
        }
        else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)
        {
            settings.IsDemo = !settings.IsDemo;
            e.Handled = true;
        }
        else if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.Control)
        {
            settings.ShowScenery = !settings.ShowScenery;
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract or Key.D0 or Key.NumPad0)
        {
            ZoomWith(e.Key);
            e.Handled = true;
        }
    }

    // The floating panel lies above: Esc closes it before the one in the column.
    private FrameworkElement? PanelForEsc()
    {
        FrameworkElement[] panels = [PullRequests, Notifications, Tomato, Updates, Docker];
        return panels.FirstOrDefault(IsFloatingOpen) ?? panels.FirstOrDefault(p => p == docked);
    }

    private void ZoomWith(Key key)
    {
        switch (key)
        {
            case Key.OemPlus or Key.Add:
                Canvas.ZoomIn();
                break;
            case Key.OemMinus or Key.Subtract:
                Canvas.ZoomOut();
                break;
            default:
                Canvas.Home();
                break;
        }
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Canvas.ZoomIn();

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Canvas.ZoomOut();

    private void ZoomFit_Click(object sender, RoutedEventArgs e) => Canvas.Fit();

    private void ZoomReset_Click(object sender, RoutedEventArgs e) => Canvas.Home();

    private void ExitDemo_Click(object sender, RoutedEventArgs e) => settings.IsDemo = false;

    // Real reads go on underneath: coming back from the demo the window finds them up to date.
    // Panel, badge and kitten follow the notifications of the set being viewed; Windows
    // only speaks about real notifications, so it stays quiet while the demo lasts.
    private void ToggleDemo()
    {
        Overlay.Close();

        if (demo is null)
        {
            demo = new DemoViewModel(viewModel.AppVersion);
            DataContext = demo;
            PullRequests.DataContext = demo.PullRequests;
            Notifications.DataContext = demo.Notifications;
            Meeting.DataContext = demo.Meeting;
            Cat.NewMessages = demo.Notifications.Listen();
            demo.Notifications.Opened += ShowInPullRequests;
            notifier.IsPaused = true;
            demo.Start();
        }
        else
        {
            demo.Stop();
            demo = null;
            DataContext = viewModel;
            PullRequests.DataContext = viewModel.PullRequests;
            Notifications.DataContext = viewModel.Notifications;
            Meeting.DataContext = viewModel.Meeting;
            Cat.NewMessages = viewModel.Notifications.Listen();
            notifier.IsPaused = false;
        }
    }

    // One row: app buttons, separator, chips, separator, resource rings, Update chip, Refresh all and
    // Setup (these last ones never shrink). Every element is 10 px from the
    // next (the app buttons carry 5 px on each side, AppButton). When the window is too narrow the bar
    // does not wrap: the buttons and the chips give up the missing room, each in proportion to how much
    // it can still shrink, and what they hide comes into view with the mouse wheel (ShrinkBox).
    private void TopBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        const double side = 5;
        var buttons = TopBarLeftBox.PreferredWidth;
        var envs = EnvsBox.PreferredWidth;
        var rest = TopBarChips.ActualWidth - EnvsBox.ActualWidth;
        var excess = buttons + envs + rest + side - TopBar.ActualWidth;

        if (excess <= 0)
        {
            TopBarLeftBox.SetSqueeze(null);
            EnvsBox.SetSqueeze(null);
        }
        else
        {
            var spareButtons = Math.Max(0, buttons - ShrinkBox.MinimumWidth);
            var spareEnvs = Math.Max(0, envs - ShrinkBox.MinimumWidth);
            var spare = spareButtons + spareEnvs;
            var share = spare > 0 ? Math.Min(1, excess / spare) : 0;
            TopBarLeftBox.SetSqueeze(buttons - spareButtons * share);
            EnvsBox.SetSqueeze(envs - spareEnvs * share);
        }

        TopBarChips.Margin = new Thickness(TopBarLeftBox.ActualWidth, 0, 0, 0);
    }
    // The environment chip in the header shows or hides the column; showing it scrolls it into view.
    // Scrolling waits for layout: the column just reopened is not measured yet.
    // The chip turns on itself around its vertical axis, like a card flipping over: it closes to
    // a line, the column toggles while it is edge-on (so the new look appears with the turn), and it
    // reopens with a slight overshoot. A click during the turn is ignored; without client-area
    // animations (Windows setting) the column toggles at once.
    private void StatusChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement chip)
        {
            return;
        }

        if (!SystemParameters.ClientAreaAnimation)
        {
            ToggleColumn(chip.DataContext);
            return;
        }

        if (chip.RenderTransform is ScaleTransform { HasAnimatedProperties: true })
        {
            return;
        }

        var flip = new ScaleTransform(1, 1);
        chip.RenderTransformOrigin = new Point(0.5, 0.5);
        chip.RenderTransform = flip;

        var close = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(110)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        close.Completed += (_, _) =>
        {
            ToggleColumn(chip.DataContext);
            var open = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } };
            open.Completed += (_, _) => flip.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            flip.BeginAnimation(ScaleTransform.ScaleXProperty, open);
        };
        flip.BeginAnimation(ScaleTransform.ScaleXProperty, close);
    }

    private void ChipCardToggle_Click(object sender, RoutedEventArgs e) => ToggleColumn(ChipCard.DataContext);

    private System.Windows.Threading.DispatcherTimer? chipCardOpen;
    private System.Windows.Threading.DispatcherTimer? chipCardClose;
    private FrameworkElement? chipCardTarget;

    // The chip's card opens after the mouse rests briefly; if it is already open on another chip
    // it moves over at once, so sweeping across the chips does not make it flicker.
    private void StatusChip_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not FrameworkElement chip)
        {
            return;
        }

        EnsureChipCardTimers();
        chipCardClose!.Stop();
        chipCardTarget = chip;
        if (ChipCard.IsOpen)
        {
            ShowChipCard();
            return;
        }

        chipCardOpen!.Stop();
        chipCardOpen.Start();
    }

    private void ChipCard_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => chipCardClose?.Stop();

    // Leaving the chip or the card, closing waits a moment: time to move from one to the other.
    private void ChipCard_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        EnsureChipCardTimers();
        chipCardOpen!.Stop();
        chipCardClose!.Stop();
        chipCardClose.Start();
    }

    private void EnsureChipCardTimers()
    {
        if (chipCardOpen is not null)
        {
            return;
        }

        chipCardOpen = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        chipCardOpen.Tick += (_, _) =>
        {
            chipCardOpen.Stop();
            if (chipCardTarget?.IsMouseOver == true)
            {
                ShowChipCard();
            }
        };
        chipCardClose = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        chipCardClose.Tick += (_, _) =>
        {
            chipCardClose.Stop();
            if (chipCardTarget?.IsMouseOver != true && ChipCard.Child?.IsMouseOver != true)
            {
                ChipCard.IsOpen = false;
            }
        };
        ChipCard.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
            [new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point((targetSize.Width - popupSize.Width) / 2, targetSize.Height), System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)];
        Deactivated += (_, _) => ChipCard.IsOpen = false;
    }

    private void ShowChipCard()
    {
        if (chipCardTarget is null)
        {
            return;
        }

        ChipCard.DataContext = chipCardTarget.DataContext;
        ChipCard.PlacementTarget = chipCardTarget;
        if (ChipCard.IsOpen)
        {
            // Changing the offset makes it recompute the position under the new chip.
            ChipCard.HorizontalOffset = ChipCard.HorizontalOffset == 0 ? 0.01 : 0;
            return;
        }

        ChipCard.IsOpen = true;
    }

    private void ToggleColumn(object? item)
    {
        if (item is not EnvironmentViewModel environment)
        {
            return;
        }

        environment.IsCollapsed = !environment.IsCollapsed;
        if (environment.IsCollapsed)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            () => (BodyColumns.ItemContainerGenerator.ContainerFromItem(environment) as FrameworkElement)?.BringIntoView(),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // Only “Exit” on the tray icon really closes: the X hides the window and reads
    // go on. If closing is cancelled, the X goes back to hiding.
    private void Exit()
    {
        exiting = true;
        Close();
        exiting = false;
    }

    // Closing interrupts the running action: for a database update that can leave the
    // database halfway through a migration, so the choice is left to whoever closes.
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!exiting)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        if (viewModel.HasWriteInProgress(out var description))
        {
            notifier.BringToFront();

            var confirmed = ConfirmDialog.Ask(
                this,
                new Soffritto.Presentation.Confirmation(
                    "Write operation in progress",
                    "Closing now interrupts the operation: an interrupted dotnet ef database update can leave the database halfway through a migration.",
                    [new("In progress", [new(description)])],
                    "Close anyway"));

            if (!confirmed)
            {
                e.Cancel = true;
                return;
            }
        }

        viewModel.Shutdown();
    }
}
