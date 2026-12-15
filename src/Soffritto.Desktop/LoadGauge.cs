using System.Windows;
using System.Windows.Media;

namespace Soffritto.Desktop;

// Machine resources at a glance, for the top bar: two thick rings, the outer one for the RAM and the
// inner one for the disk. Each is an arc from twelve o'clock, clockwise, as long as the used part and in
// the colour of its level (SystemLoad). No tracks and no texts: the figures are in the tooltip, set by
// whoever places it.
public sealed class LoadGauge : FrameworkElement
{
    public static readonly DependencyProperty RamPercentProperty = Register(nameof(RamPercent), typeof(double), 0.0);
    public static readonly DependencyProperty DiskPercentProperty = Register(nameof(DiskPercent), typeof(double), 0.0);
    public static readonly DependencyProperty RamBrushProperty = Register(nameof(RamBrush), typeof(Brush), null);
    public static readonly DependencyProperty DiskBrushProperty = Register(nameof(DiskBrush), typeof(Brush), null);

    private const double Thickness = 4;
    private const double Gap = 2;

    public double RamPercent { get => (double)GetValue(RamPercentProperty); set => SetValue(RamPercentProperty, value); }

    public double DiskPercent { get => (double)GetValue(DiskPercentProperty); set => SetValue(DiskPercentProperty, value); }

    public Brush? RamBrush { get => (Brush?)GetValue(RamBrushProperty); set => SetValue(RamBrushProperty, value); }

    public Brush? DiskBrush { get => (Brush?)GetValue(DiskBrushProperty); set => SetValue(DiskBrushProperty, value); }

    private static DependencyProperty Register(string name, Type type, object? fallback) => DependencyProperty.Register(
        name, type, typeof(LoadGauge), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext dc)
    {
        // A transparent disc, so the whole widget answers the mouse (tooltip), not only the strokes.
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var edge = Math.Min(ActualWidth, ActualHeight) / 2;
        dc.DrawEllipse(Brushes.Transparent, null, center, edge, edge);

        var outer = edge - Thickness / 2;
        Ring(dc, center, outer, RamPercent, RamBrush);
        Ring(dc, center, outer - Thickness - Gap, DiskPercent, DiskBrush);
    }

    private void Ring(DrawingContext dc, Point center, double radius, double percent, Brush? fill)
    {
        var share = Math.Clamp(percent / 100, 0, 1);
        if (fill is null || share <= 0 || radius <= 0)
        {
            return;
        }

        var pen = new Pen(fill, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (share >= 0.999)
        {
            dc.DrawEllipse(null, pen, center, radius, radius);
            return;
        }

        // The round caps stick out by half the thickness: the arc starts later and ends earlier by as
        // much, otherwise they would close the gap of a resource that is nearly full.
        var from = Thickness / 2 / radius;
        var to = Math.Max(share * 2 * Math.PI - from, from + 0.01);
        var arc = new StreamGeometry();
        using (var context = arc.Open())
        {
            context.BeginFigure(At(from), isFilled: false, isClosed: false);
            context.ArcTo(At(to), new Size(radius, radius), 0, isLargeArc: to - from > Math.PI, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
        }

        arc.Freeze();
        dc.DrawGeometry(null, pen, arc);

        Point At(double angle) => new(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle));
    }
}
