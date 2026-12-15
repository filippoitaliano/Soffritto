using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>
/// A faint inner shadow over the edges of a scrolling area, only on the sides where the content
/// continues: the cards seem to slide under the frame. It grows with the offset, like ScrollEdgeFade.
/// </summary>
public sealed class ScrollEdgeShade : FrameworkElement
{
    private const double Size = 12;
    private const byte LightAlpha = 0x1C;

    // Black on the dark cards needs more strength to be noticed at all.
    private const byte DarkAlpha = 0x59;

    public static readonly DependencyProperty ViewerProperty = DependencyProperty.Register(
        nameof(Viewer), typeof(ScrollViewer), typeof(ScrollEdgeShade), new PropertyMetadata(null, OnViewerChanged));

    public ScrollEdgeShade()
    {
        IsHitTestVisible = false;
        ThemeManager.Changed += InvalidateVisual;
    }

    public ScrollViewer? Viewer { get => (ScrollViewer?)GetValue(ViewerProperty); set => SetValue(ViewerProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Viewer is not { } viewer)
        {
            return;
        }

        var (width, height) = (ActualWidth, ActualHeight);
        Draw(new Rect(0, 0, width, Size), new Point(0, 0), new Point(0, 1), viewer.VerticalOffset);
        Draw(new Rect(0, height - Size, width, Size), new Point(0, 1), new Point(0, 0), viewer.ScrollableHeight - viewer.VerticalOffset);
        Draw(new Rect(0, 0, Size, height), new Point(0, 0), new Point(1, 0), viewer.HorizontalOffset);
        Draw(new Rect(width - Size, 0, Size, height), new Point(1, 0), new Point(0, 0), viewer.ScrollableWidth - viewer.HorizontalOffset);

        void Draw(Rect strip, Point edge, Point inside, double beyond)
        {
            var alpha = (ThemeManager.IsDark ? DarkAlpha : LightAlpha) * Math.Clamp(beyond / (2 * Size), 0, 1);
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

    private static void OnViewerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var shade = (ScrollEdgeShade)d;
        if (e.OldValue is ScrollViewer old)
        {
            old.ScrollChanged -= shade.OnScrollChanged;
        }

        if (e.NewValue is ScrollViewer viewer)
        {
            viewer.ScrollChanged += shade.OnScrollChanged;
        }

        shade.InvalidateVisual();
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e) => InvalidateVisual();
}
