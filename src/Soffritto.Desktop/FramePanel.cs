using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>
/// The surfaces that lie on the window's frame, the top bar, the columns' container and the panels (PanelPage): a rounded
/// face lighter than the frame with a thin line around it. Every colour comes from
/// <see cref="Frame"/>, the title bar's colour, so it follows the theme and the Ctrl+T scenery by itself. The line has to stand out from both the frame and the face: darker than
/// both by day, lighter than both at night.
/// </summary>
public class FramePanel : Decorator
{
    // How far the face goes from the frame's colour towards its light: the cards' ivory by day, so the
    // bar does not look cold next to them, white at night.
    private static readonly Color Ivory = Color.FromRgb(0xFF, 0xFD, 0xF7);
    private const double LightLift = 0.92;
    private const double DarkLift = 0.11;

    public static readonly DependencyProperty PaddingProperty = DependencyProperty.Register(
        nameof(Padding), typeof(Thickness), typeof(FramePanel), new FrameworkPropertyMetadata(default(Thickness), FrameworkPropertyMetadataOptions.AffectsMeasure));

    private readonly SolidColorBrush surface = new(Colors.DimGray);
    private readonly SolidColorBrush line = new(Colors.DimGray);
    private SolidColorBrush? frame;

    /// <summary>The space between the face's edge and the content.</summary>
    public Thickness Padding { get => (Thickness)GetValue(PaddingProperty); set => SetValue(PaddingProperty, value); }

    public double Radius { get; set; } = 16;

    /// <summary>The face's own opaque colour: what has to blend into it (ShrinkBox) paints with it.</summary>
    public Brush Surface => surface;

    /// <summary>The colour around the panel; while it animates the panel follows it.</summary>
    public SolidColorBrush? Frame
    {
        get => frame;
        set
        {
            if (frame is not null)
            {
                frame.Changed -= OnFrameChanged;
            }

            frame = value;
            if (frame is not null)
            {
                frame.Changed += OnFrameChanged;
                Tint();
            }
        }
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var (across, down) = (Padding.Left + Padding.Right, Padding.Top + Padding.Bottom);
        Child?.Measure(new Size(Math.Max(0, constraint.Width - across), Math.Max(0, constraint.Height - down)));
        var content = Child?.DesiredSize ?? default;
        return new Size(content.Width + across, content.Height + down);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(
            Padding.Left,
            Padding.Top,
            Math.Max(0, arrangeSize.Width - Padding.Left - Padding.Right),
            Math.Max(0, arrangeSize.Height - Padding.Top - Padding.Bottom)));
        return arrangeSize;
    }

    // Filled shapes one inside the other instead of a stroke: no seam of the frame between line and face.
    protected override void OnRender(DrawingContext dc)
    {
        var face = new Rect(RenderSize);
        if (face.Width <= 2 || face.Height <= 2)
        {
            return;
        }

        dc.DrawRoundedRectangle(line, null, face, Radius, Radius);
        face.Inflate(-1, -1);
        dc.DrawRoundedRectangle(surface, null, face, Radius - 1, Radius - 1);
    }

    private void OnFrameChanged(object? sender, EventArgs e) => Tint();

    private void Tint()
    {
        var color = frame!.Color;
        var dark = ThemeManager.IsDark;
        surface.Color = dark ? Mix(color, Colors.White, DarkLift) : Mix(color, Ivory, LightLift);
        line.Color = dark ? Mix(surface.Color, Colors.White, 0.14) : Mix(color, Colors.Black, 0.13);
    }

    private static Color Mix(Color from, Color to, double share) => Color.FromRgb(
        (byte)(from.R + ((to.R - from.R) * share)),
        (byte)(from.G + ((to.G - from.G) * share)),
        (byte)(from.B + ((to.B - from.B) * share)));
}
