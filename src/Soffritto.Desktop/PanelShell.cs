using System.Windows;
using System.Windows.Controls;

namespace Soffritto.Desktop;

/// <summary>
/// The skeleton the panels share: the paper of <see cref="PanelPage"/>, the header with the title, the button
/// that shrinks the panel and the one that closes it, then the body. A panel gives its <see cref="Title"/>, the
/// <see cref="CloseToolTip"/> that says what closing does to it, and, when it has them, a <see cref="Subtitle"/>
/// and a <see cref="HeaderExtra"/> button; margins, styles and behaviour are the same for every panel.
/// </summary>
[TemplatePart(Name = PagePart, Type = typeof(PanelPage))]
[TemplatePart(Name = ClosePart, Type = typeof(Button))]
[TemplatePart(Name = DockPart, Type = typeof(Button))]
public sealed class PanelShell : ContentControl
{
    private const string PagePart = "PART_Page";
    private const string ClosePart = "PART_Close";
    private const string DockPart = "PART_Dock";

    private PanelPage? page;
    private Button? close;
    private Button? dock;

    /// <summary>
    /// The click on the header's dock button, on its way up to the window: the window puts the panel in the
    /// column on the right, or takes it back to floating when it is already there.
    /// </summary>
    public static readonly RoutedEvent DockRequestedEvent = EventManager.RegisterRoutedEvent(
        "DockRequested", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(PanelShell));

    /// <summary>
    /// True on a panel sitting in the window's right-hand column, and on everything inside it: the header
    /// drops the shrink button, which belongs to the floating panel, and the dock button sends it back.
    /// The window sets it on the panel (MainWindow.Dock).
    /// </summary>
    public static readonly DependencyProperty IsDockedProperty = DependencyProperty.RegisterAttached(
        "IsDocked", typeof(bool), typeof(PanelShell), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(PanelShell), new PropertyMetadata(string.Empty));

    /// <summary>Under the title: a line of text, or markup when the panel needs links (the setup).</summary>
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(
        nameof(Subtitle), typeof(object), typeof(PanelShell), new PropertyMetadata(null));

    /// <summary>A button of the panel's own in the header, before the shrink one (the Pomodoro's “open in the browser”).</summary>
    public static readonly DependencyProperty HeaderExtraProperty = DependencyProperty.Register(
        nameof(HeaderExtra), typeof(object), typeof(PanelShell), new PropertyMetadata(null));

    /// <summary>Next to the title: the panel's own mark, like the pull requests' <see cref="StatusDot"/>.</summary>
    public static readonly DependencyProperty TitleExtraProperty = DependencyProperty.Register(
        nameof(TitleExtra), typeof(object), typeof(PanelShell), new PropertyMetadata(null));

    /// <summary>A layer between the paper and the content, over the whole panel: the pull requests' loading stripes.</summary>
    public static readonly DependencyProperty OverlayProperty = DependencyProperty.Register(
        nameof(Overlay), typeof(object), typeof(PanelShell), new PropertyMetadata(null));

    public static readonly DependencyProperty CloseToolTipProperty = DependencyProperty.Register(
        nameof(CloseToolTip), typeof(string), typeof(PanelShell), new PropertyMetadata(string.Empty));

    /// <summary>True for a panel whose content reaches the paper's edge, because it ends with a footer of its own (the setup).</summary>
    public static readonly DependencyProperty BodyToEdgeProperty = DependencyProperty.Register(
        nameof(BodyToEdge), typeof(bool), typeof(PanelShell), new PropertyMetadata(false));

    /// <summary>False while the panel must stay open (the setup without a usable configuration): no close, no shrink.</summary>
    public static readonly DependencyProperty ShowButtonsProperty = DependencyProperty.Register(
        nameof(ShowButtons), typeof(bool), typeof(PanelShell), new PropertyMetadata(true));

    /// <summary>False for a panel that has nothing to gain from the column on the right.</summary>
    public static readonly DependencyProperty CanDockProperty = DependencyProperty.Register(
        nameof(CanDock), typeof(bool), typeof(PanelShell), new PropertyMetadata(true));

    /// <summary>The close button was clicked: what closing means is the panel's business.</summary>
    public event Action? CloseRequested;

    public static bool GetIsDocked(DependencyObject element) => (bool)element.GetValue(IsDockedProperty);

    public static void SetIsDocked(DependencyObject element, bool value) => element.SetValue(IsDockedProperty, value);

    public bool CanDock { get => (bool)GetValue(CanDockProperty); set => SetValue(CanDockProperty, value); }

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    public object? Subtitle { get => GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }

    public object? HeaderExtra { get => GetValue(HeaderExtraProperty); set => SetValue(HeaderExtraProperty, value); }

    public object? TitleExtra { get => GetValue(TitleExtraProperty); set => SetValue(TitleExtraProperty, value); }

    public object? Overlay { get => GetValue(OverlayProperty); set => SetValue(OverlayProperty, value); }

    public string CloseToolTip { get => (string)GetValue(CloseToolTipProperty); set => SetValue(CloseToolTipProperty, value); }

    public bool BodyToEdge { get => (bool)GetValue(BodyToEdgeProperty); set => SetValue(BodyToEdgeProperty, value); }

    public bool ShowButtons { get => (bool)GetValue(ShowButtonsProperty); set => SetValue(ShowButtonsProperty, value); }

    /// <summary>
    /// The panel's paper, which the window gives its frame to (MainWindow): asking for it applies the template,
    /// because the window reads it before the panel has ever been shown.
    /// </summary>
    public PanelPage Page
    {
        get
        {
            ApplyTemplate();
            return page!;
        }
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        if (close is not null)
        {
            close.Click -= OnClose;
        }

        if (dock is not null)
        {
            dock.Click -= OnDock;
        }

        page = GetTemplateChild(PagePart) as PanelPage;
        close = GetTemplateChild(ClosePart) as Button;
        dock = GetTemplateChild(DockPart) as Button;

        if (close is not null)
        {
            close.Click += OnClose;
        }

        if (dock is not null)
        {
            dock.Click += OnDock;
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void OnDock(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        RaiseEvent(new RoutedEventArgs(DockRequestedEvent, this));
    }
}
