using System.Windows;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>
/// A faint inner shadow over the edges of the canvas or of a panel's scrolling content, only on the sides
/// where the content continues: the cards seem to slide under the frame. It grows with the offset, like
/// ScrollEdgeFade, which drives it in the panels (PanelScroll style).
/// </summary>
public sealed class ScrollEdgeShade : FrameworkElement
{
    private const double Size = 12;
    private const byte LightAlpha = 0x1C;

    // Black on the dark cards needs more strength to be noticed at all.
    private const byte DarkAlpha = 0x59;

    public static readonly DependencyProperty CanvasProperty = DependencyProperty.Register(
        nameof(Canvas), typeof(ZoomCanvas), typeof(ScrollEdgeShade), new PropertyMetadata(null, OnCanvasChanged));

    private Thickness shown;

    public ScrollEdgeShade()
    {
        IsHitTestVisible = false;
        ThemeManager.Changed += InvalidateVisual;
    }

    public ZoomCanvas? Canvas { get => (ZoomCanvas?)GetValue(CanvasProperty); set => SetValue(CanvasProperty, value); }

    /// <summary>Without a canvas: how much content is hidden beyond each side.</summary>
    public void Show(Thickness beyond)
    {
        if (beyond != shown)
        {
            shown = beyond;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var beyond = Canvas?.Beyond ?? shown;
        var (width, height) = (ActualWidth, ActualHeight);
        Draw(new Rect(0, 0, width, Size), new Point(0, 0), new Point(0, 1), beyond.Top);
        Draw(new Rect(0, height - Size, width, Size), new Point(0, 1), new Point(0, 0), beyond.Bottom);
        Draw(new Rect(0, 0, Size, height), new Point(0, 0), new Point(1, 0), beyond.Left);
        Draw(new Rect(width - Size, 0, Size, height), new Point(1, 0), new Point(0, 0), beyond.Right);

        void Draw(Rect strip, Point edge, Point inside, double hidden)
        {
            var alpha = (ThemeManager.IsDark ? DarkAlpha : LightAlpha) * Math.Clamp(hidden / (2 * Size), 0, 1);
            if (alpha < 1)
            {
                return;
            }

            var brush = new LinearGradientBrush
            {
                StartPoint = edge,
                EndPoint = inside,
                GradientStops =
                {
                    new GradientStop(Color.FromArgb((byte)alpha, 0, 0, 0), 0),
                    new GradientStop(Color.FromArgb((byte)(alpha * 0.3), 0, 0, 0), 0.45),
                    new GradientStop(Color.FromArgb(0, 0, 0, 0), 1),
                },
            };
            brush.Freeze();
            drawingContext.DrawRectangle(brush, null, strip);
        }
    }

    private static void OnCanvasChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var shade = (ScrollEdgeShade)d;
        if (e.OldValue is ZoomCanvas old)
        {
            old.ViewChanged -= shade.InvalidateVisual;
        }

        if (e.NewValue is ZoomCanvas canvas)
        {
            canvas.ViewChanged += shade.InvalidateVisual;
        }

        shade.InvalidateVisual();
    }
}
