using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Soffritto.Desktop;

/// <summary>
/// The surface the environment columns lie on: it moves in every direction by dragging its empty space
/// (or anything, with the middle button) and zooms around the mouse with Ctrl + wheel, which is also what
/// a touchpad's pinch sends. The wheel alone moves it up and down, with Shift sideways. It opens at
/// <see cref="Home"/>: 100%, with the content's top left corner in its own. It has no borders, but a piece
/// of the content always stays in view.
/// </summary>
public sealed class ZoomCanvas : Decorator
{
    private const double MinimumZoom = 0.25;
    private const double MaximumZoom = 2;
    private const double WheelFactor = 1.1;
    private const double PixelsPerLine = 16;

    // What stays in view of the content dragged away, per side.
    private const double Reachable = 120;

    // The air around an element brought into view.
    private const double Air = 8;

    private static readonly double[] Steps = [0.25, 0.33, 0.5, 0.67, 0.75, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2];
    private static readonly TimeSpan WheelTime = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan MoveTime = TimeSpan.FromMilliseconds(260);
    private static readonly View HomeView = new(1, 0, 0);

    private static readonly DependencyPropertyKey ZoomTextPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(ZoomText), typeof(string), typeof(ZoomCanvas), new PropertyMetadata("100%"));

    /// <summary>The zoom as a percentage, for the label between the zoom buttons.</summary>
    public static readonly DependencyProperty ZoomTextProperty = ZoomTextPropertyKey.DependencyProperty;

    // From 0 to 1 along the way between two views.
    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        "Progress", typeof(double), typeof(ZoomCanvas), new PropertyMetadata(1.0, (d, e) => ((ZoomCanvas)d).OnProgress((double)e.NewValue)));

    private readonly MatrixTransform transform = new();
    private View view = HomeView;
    private View from = HomeView;
    private View target = HomeView;
    private Drag? drag;
    private bool moving;

    // A double click on the empty space alternates the two views, starting from the whole content.
    private bool fitNext = true;

    public ZoomCanvas()
    {
        AddHandler(RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler(OnBringIntoView));
    }

    /// <summary>Zoom or position changed, or how much content there is.</summary>
    public event Action? ViewChanged;

    public string ZoomText => (string)GetValue(ZoomTextProperty);

    public double Zoom => view.Zoom;

    /// <summary>Where the content's top left corner is, from the canvas' own.</summary>
    public Point Origin => new(view.X, view.Y);

    /// <summary>How much content lies beyond each side; negative where there is empty space.</summary>
    public Thickness Beyond
    {
        get
        {
            var size = ContentSize(view.Zoom);
            return new Thickness(-view.X, -view.Y, view.X + size.Width - ActualWidth, view.Y + size.Height - ActualHeight);
        }
    }

    /// <summary>Back to the zoom and position of the opening.</summary>
    public void Home() => MoveTo(HomeView, MoveTime);

    /// <summary>The whole content in view, in the centre; it never zooms in.</summary>
    public void Fit()
    {
        var size = ContentSize(1);
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        var zoom = Math.Clamp(Math.Min(ActualWidth / size.Width, ActualHeight / size.Height), MinimumZoom, 1);
        MoveTo(new View(zoom, (ActualWidth - (size.Width * zoom)) / 2, Math.Max(0, (ActualHeight - (size.Height * zoom)) / 2)), MoveTime);
    }

    public void ZoomIn() => ZoomAround(Centre, Steps.FirstOrDefault(s => s > target.Zoom + 0.005, MaximumZoom), MoveTime);

    public void ZoomOut() => ZoomAround(Centre, Steps.LastOrDefault(s => s < target.Zoom - 0.005, MinimumZoom), MoveTime);

    private Point Centre => new(ActualWidth / 2, ActualHeight / 2);

    private Size ContentSize(double zoom) => Child is { } child ? new Size(child.DesiredSize.Width * zoom, child.DesiredSize.Height * zoom) : default;

    protected override Size MeasureOverride(Size constraint)
    {
        Child?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return default;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        if (Child is { } child)
        {
            child.RenderTransform = transform;
            child.Arrange(new Rect(child.DesiredSize));
        }

        return arrangeSize;
    }

    // The window resized, a column hidden, a card grown: what was in view must still be within reach.
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Settle();
    }

    protected override void OnChildDesiredSizeChanged(UIElement child)
    {
        base.OnChildDesiredSizeChanged(child);
        Dispatcher.BeginInvoke(Settle, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // Transparent, but drawn: it is what makes the empty space answer the mouse.
    protected override void OnRender(DrawingContext drawingContext)
        => drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (drag is null && e.ChangedButton == MouseButton.Left && e.ClickCount == 2 && ReferenceEquals(e.OriginalSource, this))
        {
            if (fitNext)
            {
                Fit();
            }
            else
            {
                Home();
            }

            fitNext = !fitNext;
            e.Handled = true;
            return;
        }

        var starts = e.ChangedButton == MouseButton.Middle ? IsInside(e.OriginalSource) : e.ChangedButton == MouseButton.Left && ReferenceEquals(e.OriginalSource, this);
        if (drag is null && starts && CaptureMouse())
        {
            MoveTo(view, TimeSpan.Zero);
            drag = new Drag(e.ChangedButton, e.GetPosition(this), view);
            e.Handled = true;
        }
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (drag is { } current)
        {
            var moved = e.GetPosition(this) - current.Start;
            MoveTo(current.From with { X = current.From.X + moved.X, Y = current.From.Y + moved.Y }, TimeSpan.Zero);
            e.Handled = true;
        }
    }

    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseUp(e);
        if (drag?.Button == e.ChangedButton)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    // Also when the capture is taken away (Alt+Tab, a dialog): the drag never stays stuck. The event
    // bubbles up from the controls inside too, which have nothing to do with the drag.
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (ReferenceEquals(e.OriginalSource, this))
        {
            drag = null;
        }
    }

    protected override void OnQueryCursor(QueryCursorEventArgs e)
    {
        base.OnQueryCursor(e);
        if (drag is not null || ReferenceEquals(e.OriginalSource, this))
        {
            e.Cursor = Cursors.SizeAll;
            e.Handled = true;
        }
    }

    // Before the lists inside the cards: they would turn the zoom and the sideways move into their own scroll.
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (!IsInside(e.OriginalSource))
        {
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            var zoom = target.Zoom * Math.Pow(WheelFactor, (double)e.Delta / Mouse.MouseWheelDeltaForOneLine);
            ZoomAround(e.GetPosition(this), zoom, WheelTime);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Shift && ShiftWheelScroll.HorizontalTarget(e.OriginalSource as DependencyObject) is null)
        {
            MoveBy(WheelStep(e), 0);
            e.Handled = true;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!e.Handled && IsInside(e.OriginalSource))
        {
            MoveBy(0, WheelStep(e));
            e.Handled = true;
        }
    }

    private static double WheelStep(MouseWheelEventArgs e)
        => SystemParameters.WheelScrollLines * PixelsPerLine * e.Delta / Mouse.MouseWheelDeltaForOneLine;

    // The drop-downs' events arrive here too, through the logical tree, but they are windows of their own.
    private bool IsInside(object source) => source is not Visual visual || ReferenceEquals(visual, this) || IsAncestorOf(visual);

    private void OnBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (e.TargetObject is not UIElement element || ReferenceEquals(element, this) || !IsAncestorOf(element))
        {
            return;
        }

        e.Handled = true;
        var area = element.TransformToAncestor(this).TransformBounds(e.TargetRect.IsEmpty ? new Rect(element.RenderSize) : e.TargetRect);
        var (x, y) = (Shift(area.Left, area.Right, ActualWidth), Shift(area.Top, area.Bottom, ActualHeight));
        if (x != 0 || y != 0)
        {
            MoveTo(view with { X = view.X + x, Y = view.Y + y }, MoveTime);
        }

        // The shortest move. What is larger than the canvas stays where it is while a piece of it is in
        // view, otherwise it shows its beginning: a focused button that gets disabled (a start in progress)
        // hands the focus to the nearest focusable ancestor, the whole board or a column's card list, and
        // its request must not throw the view back to the start.
        static double Shift(double start, double end, double size)
        {
            if (end - start > size)
            {
                return start < size && end > 0 ? 0 : Air - start;
            }

            return start < 0 ? Air - start : end > size ? size - Air - end : 0;
        }
    }

    private void MoveBy(double x, double y) => MoveTo(view with { X = view.X + x, Y = view.Y + y }, TimeSpan.Zero);

    // The content's point under the anchor stays there. It starts from where the view is going, so quick
    // notches add up. Rounded, so that as many notches back give 100% again.
    private void ZoomAround(Point anchor, double zoom, TimeSpan time)
    {
        zoom = Math.Round(Math.Clamp(zoom, MinimumZoom, MaximumZoom), 3);
        var ratio = zoom / target.Zoom;
        MoveTo(new View(zoom, anchor.X - ((anchor.X - target.X) * ratio), anchor.Y - ((anchor.Y - target.Y) * ratio)), time);
    }

    private void MoveTo(View destination, TimeSpan time)
    {
        from = view;
        target = Reach(destination);
        if (time == TimeSpan.Zero || !SystemParameters.ClientAreaAnimation)
        {
            moving = false;
            BeginAnimation(ProgressProperty, null);
            Show(target);
            return;
        }

        moving = true;
        BeginAnimation(ProgressProperty, new DoubleAnimation(0, 1, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void OnProgress(double progress)
    {
        moving = progress < 1;
        Show(moving ? new View(Between(from.Zoom, target.Zoom), Between(from.X, target.X), Between(from.Y, target.Y)) : target);

        double Between(double start, double end) => start + ((end - start) * progress);
    }

    private void Settle()
    {
        target = Reach(target);
        if (!moving)
        {
            Show(target);
        }
    }

    // On whole screen pixels, or the still texts would look blurred.
    private View Reach(View wanted)
    {
        var size = ContentSize(wanted.Zoom);
        var dpi = VisualTreeHelper.GetDpi(this);
        return wanted with
        {
            X = Math.Round(Limit(wanted.X, size.Width, ActualWidth) * dpi.DpiScaleX) / dpi.DpiScaleX,
            Y = Math.Round(Limit(wanted.Y, size.Height, ActualHeight) * dpi.DpiScaleY) / dpi.DpiScaleY,
        };

        static double Limit(double start, double content, double size)
        {
            var kept = Math.Min(Reachable, Math.Min(content, size));
            return Math.Clamp(start, kept - content, size - kept);
        }
    }

    private void Show(View shown)
    {
        view = shown;
        transform.Matrix = new Matrix(shown.Zoom, 0, 0, shown.Zoom, shown.X, shown.Y);
        SetValue(ZoomTextPropertyKey, $"{Math.Round(shown.Zoom * 100)}%");
        ViewChanged?.Invoke();
    }

    private sealed record View(double Zoom, double X, double Y);

    private sealed record Drag(MouseButton Button, Point Start, View From);
}
