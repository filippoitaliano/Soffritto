using System.Windows;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>
/// The fade of a scrolling area painted over its content in the colour behind it (ScrollViewer template in
/// App.xaml, driven by <see cref="ScrollEdgeFade"/>). It lets the mouse through.
/// </summary>
public sealed class ScrollEdgeVeil : FrameworkElement
{
    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.Register(
        nameof(Surface), typeof(Brush), typeof(ScrollEdgeVeil), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private Thickness fade;
    private double left;
    private double right;

    public ScrollEdgeVeil()
    {
        IsHitTestVisible = false;
    }

    public Brush? Surface { get => (Brush?)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }

    /// <param name="edges">How many pixels fade on each side; 0 where nothing continues.</param>
    /// <param name="insetLeft">Kept clear on the left of the top and bottom fades.</param>
    /// <param name="insetRight">Kept clear on the right of the top and bottom fades.</param>
    public void Show(Thickness edges, double insetLeft, double insetRight)
    {
        if (edges == fade && insetLeft == left && insetRight == right)
        {
            return;
        }

        (fade, left, right) = (edges, insetLeft, insetRight);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Surface is not SolidColorBrush { Color: var color })
        {
            return;
        }

        var (width, height) = (RenderSize.Width, RenderSize.Height);
        var across = width - left - right;
        Draw(new Rect(left, 0, Math.Max(0, across), fade.Top), new Point(0, 0), new Point(0, 1));
        Draw(new Rect(left, Math.Max(0, height - fade.Bottom), Math.Max(0, across), fade.Bottom), new Point(0, 1), new Point(0, 0));
        Draw(new Rect(0, 0, fade.Left, height), new Point(0, 0), new Point(1, 0));
        Draw(new Rect(Math.Max(0, width - fade.Right), 0, fade.Right, height), new Point(1, 0), new Point(0, 0));

        void Draw(Rect strip, Point edge, Point inside)
        {
            if (strip.Width <= 0 || strip.Height <= 0)
            {
                return;
            }

            // Towards the same colour without alpha: plain Transparent is white and would leave a light haze at night.
            var brush = new LinearGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B), edge, inside);
            brush.Freeze();
            drawingContext.DrawRectangle(brush, null, strip);
        }
    }
}
