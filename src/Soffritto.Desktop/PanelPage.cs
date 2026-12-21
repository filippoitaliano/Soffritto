using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Soffritto.Desktop;

/// <summary>
/// The background of the floating panels and of the setup: the same paper and the same border as
/// the columns' container, without the dots, plus a shadow. It goes behind the content, as a sibling and not as its
/// parent, because the shadow's effect would blur the texts. The window assigns <see cref="FramePanel.Frame"/>.
/// The previous cream background is the PanelGradient style in App.xaml.
/// </summary>
public sealed class PanelPage : FramePanel
{
    /// <summary>
    /// False for a paper that is not floating over anything, and casts no shadow: the panel docked beside the
    /// columns. It is a property and not Effect set from the outside, because the shadow is assigned here, and a
    /// local value wins over any trigger that tried to clear it.
    /// </summary>
    public static readonly DependencyProperty HasShadowProperty = DependencyProperty.Register(
        nameof(HasShadow), typeof(bool), typeof(PanelPage), new PropertyMetadata(true, OnHasShadowChanged));

    public PanelPage()
    {
        Radius = 28;
        Padding = new Thickness(1);
        Child = new RoundedStage { Radius = 27, Children = { new DottedBackdrop { HasDots = false } } };
        Effect = Shadow();
    }

    public bool HasShadow { get => (bool)GetValue(HasShadowProperty); set => SetValue(HasShadowProperty, value); }

    private static DropShadowEffect Shadow() => new()
    {
        Direction = 270,
        ShadowDepth = 6,
        BlurRadius = 28,
        Opacity = 0.24,
        Color = Color.FromRgb(0x5C, 0x4A, 0x2A),
    };

    private static void OnHasShadowChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
        => ((PanelPage)element).Effect = (bool)e.NewValue ? Shadow() : null;
}
