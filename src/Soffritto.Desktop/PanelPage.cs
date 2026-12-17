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
    public PanelPage()
    {
        Radius = 28;
        Padding = new Thickness(1);
        Child = new RoundedStage { Radius = 27, Children = { new DottedBackdrop { HasDots = false } } };
        Effect = new DropShadowEffect
        {
            Direction = 270,
            ShadowDepth = 6,
            BlurRadius = 28,
            Opacity = 0.24,
            Color = Color.FromRgb(0x5C, 0x4A, 0x2A),
        };
    }
}
