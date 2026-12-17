using System.Windows;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>
/// A small, thin meander in the middle of an empty space, in the colour of the card border. It is for
/// data that is simply not there: no problem to report and nothing useful to write. Where a text
/// explains, reassures or suggests what to do (empty logs, the Playwright preview) the text stays. An open section with nothing inside draws it by itself (<see cref="Reveal"/>).
/// </summary>
public sealed class GreekKey : FrameworkElement
{
    /// <summary>The height it takes in a list or in a section.</summary>
    public const double LineHeight = 22;

    private const double KeyWidth = 6;
    private const double KeyHeight = 6;
    private const double KeyStep = 9;
    private const int Keys = 5;
    private const double KeysWidth = (Keys - 1) * KeyStep + KeyWidth;

    private static readonly DependencyProperty LineProperty = DependencyProperty.Register(
        "Line", typeof(Brush), typeof(GreekKey), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public GreekKey()
    {
        IsHitTestVisible = false;
        SetResourceReference(LineProperty, "Theme.CardBorder");
    }

    /// <summary>Draws it in the middle of <paramref name="area"/>.</summary>
    public static void Draw(DrawingContext drawingContext, Brush brush, Size area)
    {
        var pen = new Pen(brush, 1) { LineJoin = PenLineJoin.Miter, StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
        pen.Freeze();

        // A Greek key over a baseline: each unit rises from the base, turns right, down and curls
        // inwards. Half-pixel offsets keep the 1 px lines sharp.
        var left = Math.Round((area.Width - KeysWidth) / 2) + 0.5;
        var bottom = Math.Round((area.Height + KeyHeight) / 2) + 0.5;
        var top = bottom - KeyHeight;

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(left - 3, bottom), false, false);
            context.LineTo(new Point(left + KeysWidth + 3, bottom), true, false);

            for (var i = 0; i < Keys; i++)
            {
                var x = left + i * KeyStep;
                context.BeginFigure(new Point(x, bottom), false, false);
                context.PolyLineTo(
                    [
                        new Point(x, top),
                        new Point(x + KeyWidth, top),
                        new Point(x + KeyWidth, bottom - 2),
                        new Point(x + 3, bottom - 2),
                        new Point(x + 3, top + 2),
                    ],
                    true,
                    false);
            }
        }

        geometry.Freeze();
        drawingContext.PushOpacity(0.9);
        drawingContext.DrawGeometry(null, pen, geometry);
        drawingContext.Pop();
    }

    protected override Size MeasureOverride(Size availableSize) => new(KeysWidth + 8, LineHeight);

    protected override void OnRender(DrawingContext drawingContext)
        => Draw(drawingContext, (Brush)GetValue(LineProperty), RenderSize);
}
