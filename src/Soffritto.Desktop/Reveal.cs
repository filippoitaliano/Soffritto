using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Soffritto.Desktop;

/// <summary>
/// Shows or hides its content with a short animation instead of a jump: the height opens from 0
/// (or closes to 0) while the content fades, so what sits below slides instead of jumping. Use
/// <see cref="Shown"/> in place of the content's Visibility binding. The first value is applied as
/// it is; once closed the element is collapsed, so hidden content takes no focus and no layout.
/// </summary>
public sealed class Reveal : Decorator
{
    public static readonly DependencyProperty ShownProperty = DependencyProperty.Register(
        nameof(Shown), typeof(Visibility), typeof(Reveal),
        new FrameworkPropertyMetadata(Visibility.Visible, OnShownChanged));

    private static readonly DependencyProperty OpennessProperty = DependencyProperty.Register(
        "Openness", typeof(double), typeof(Reveal),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private static readonly Duration OpenDuration = TimeSpan.FromMilliseconds(180);
    private static readonly Duration CloseDuration = TimeSpan.FromMilliseconds(150);

    public Visibility Shown
    {
        get => (Visibility)GetValue(ShownProperty);
        set => SetValue(ShownProperty, value);
    }

    private double Openness => (double)GetValue(OpennessProperty);

    // An open section with nothing inside (every child collapsed) shows a small, thin meander in
    // the middle instead of a void: the card border's colour, a few units wide.
    private const double OrnamentHeight = 22;
    private const double KeyWidth = 6;
    private const double KeyHeight = 6;
    private const double KeyStep = 9;
    private const int Keys = 5;

    private bool isEmpty;

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null)
        {
            return default;
        }

        Child.Measure(new Size(constraint.Width, double.PositiveInfinity));
        var desired = Child.DesiredSize;
        var empty = desired.Height < 0.5;
        if (empty != isEmpty)
        {
            isEmpty = empty;
            Dispatcher.BeginInvoke(InvalidateVisual, System.Windows.Threading.DispatcherPriority.Render);
        }

        var height = isEmpty ? OrnamentHeight : desired.Height;
        return new Size(desired.Width, Math.Min(constraint.Height, height * Openness));
    }

    // The content keeps its full height and is clipped while the height animates, so it does not
    // squash or reflow.
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(0, 0, arrangeSize.Width, Math.Max(arrangeSize.Height, Child.DesiredSize.Height)));
        ClipToBounds = Openness < 1;
        return arrangeSize;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (!isEmpty || Child is null)
        {
            return;
        }

        var brush = TryFindResource("Theme.CardBorder") as Brush ?? Brushes.Gray;
        var pen = new Pen(brush, 1) { LineJoin = PenLineJoin.Miter, StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
        pen.Freeze();

        // A Greek key over a baseline: each unit rises from the base, turns right, down and curls
        // inwards. Half-pixel offsets keep the 1 px lines sharp.
        var width = (Keys - 1) * KeyStep + KeyWidth;
        var left = Math.Round((ActualWidth - width) / 2) + 0.5;
        var bottom = Math.Round((OrnamentHeight + KeyHeight) / 2) + 0.5;
        var top = bottom - KeyHeight;

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(left - 3, bottom), false, false);
            context.LineTo(new Point(left + width + 3, bottom), true, false);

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

    private static void OnShownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var reveal = (Reveal)d;
        var shown = (Visibility)e.NewValue == Visibility.Visible;

        if (!reveal.IsLoaded)
        {
            reveal.BeginAnimation(OpennessProperty, null);
            reveal.BeginAnimation(OpacityProperty, null);
            reveal.SetValue(OpennessProperty, shown ? 1.0 : 0.0);
            reveal.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        var duration = shown ? OpenDuration : CloseDuration;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var wasHidden = reveal.Visibility == Visibility.Collapsed;
        if (shown)
        {
            reveal.Visibility = Visibility.Visible;
        }

        var height = new DoubleAnimation(shown ? 1 : 0, duration) { EasingFunction = ease };
        if (!shown)
        {
            height.Completed += (_, _) =>
            {
                if (reveal.Shown != Visibility.Visible)
                {
                    reveal.Visibility = Visibility.Collapsed;
                }
            };
        }

        var fade = new DoubleAnimation(shown ? 1 : 0, duration) { EasingFunction = ease };
        if (wasHidden)
        {
            fade.From = 0;
        }

        reveal.BeginAnimation(OpennessProperty, height);
        reveal.BeginAnimation(OpacityProperty, fade);
    }
}
