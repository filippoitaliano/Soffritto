using System.Windows;
using System.Windows.Media;

namespace Soffritto.Desktop;

// Machine resources without text, for the top bar: two concentric rings, the outer one for the disk
// and the inner one for the RAM. Each ring is its track (the free part) with an arc over it from
// twelve o'clock, clockwise, as long as the used part and in the colour of its level (SystemLoad).
// The figures are in the tooltip, set by whoever places it.
public sealed class LoadRings : FrameworkElement
{
    public static readonly DependencyProperty DiskPercentProperty = Register(nameof(DiskPercent), typeof(double), 0.0);
    public static readonly DependencyProperty RamPercentProperty = Register(nameof(RamPercent), typeof(double), 0.0);
    public static readonly DependencyProperty DiskBrushProperty = Register(nameof(DiskBrush), typeof(Brush), null);
    public static readonly DependencyProperty RamBrushProperty = Register(nameof(RamBrush), typeof(Brush), null);
    public static readonly DependencyProperty TrackProperty = Register(nameof(Track), typeof(Brush), null);

    private const double Thickness = 3.5;
    private const double Gap = 1.5;

    public double DiskPercent { get => (double)GetValue(DiskPercentProperty); set => SetValue(DiskPercentProperty, value); }

    public double RamPercent { get => (double)GetValue(RamPercentProperty); set => SetValue(RamPercentProperty, value); }

    public Brush? DiskBrush { get => (Brush?)GetValue(DiskBrushProperty); set => SetValue(DiskBrushProperty, value); }

    public Brush? RamBrush { get => (Brush?)GetValue(RamBrushProperty); set => SetValue(RamBrushProperty, value); }

    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    private static DependencyProperty Register(string name, Type type, object? fallback) => DependencyProperty.Register(
        name, type, typeof(LoadRings), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext dc)
    {
        // A transparent disc, so the whole widget answers the mouse (tooltip), not only the strokes.
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var outer = Math.Min(ActualWidth, ActualHeight) / 2 - Thickness / 2;
        dc.DrawEllipse(Brushes.Transparent, null, center, outer + Thickness / 2, outer + Thickness / 2);

        Ring(dc, center, outer, DiskPercent, DiskBrush);
        Ring(dc, center, outer - Thickness - Gap, RamPercent, RamBrush);
    }

    private void Ring(DrawingContext dc, Point center, double radius, double percent, Brush? fill)
    {
        if (radius <= 0)
        {
            return;
        }

        dc.DrawEllipse(null, new Pen(Track ?? Brushes.LightGray, Thickness), center, radius, radius);

        var share = Math.Clamp(percent / 100, 0, 1);
        if (fill is null || share <= 0)
        {
            return;
        }

        var pen = new Pen(fill, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (share >= 0.999)
        {
            dc.DrawEllipse(null, pen, center, radius, radius);
            return;
        }

        var angle = share * 2 * Math.PI;
        var start = new Point(center.X, center.Y - radius);
        var end = new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle));
        var arc = new StreamGeometry();
        using (var context = arc.Open())
        {
            context.BeginFigure(start, isFilled: false, isClosed: false);
            context.ArcTo(end, new Size(radius, radius), 0, isLargeArc: share > 0.5, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
        }

        arc.Freeze();
        dc.DrawGeometry(null, pen, arc);
    }
}
