using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Soffritto.Desktop;

// A top-bar section that its handle (ShrinkGrip) can narrow: the content keeps its own width and
// the box shows a window onto it. What does not fit fades at the edge and comes into view with the
// mouse wheel. Without a limit, or with a limit as wide as the content, the box is as wide as the
// content. The limit is saved under SettingsKey (AppSettings), so it survives a restart. On top of it
// the bar can squeeze the box when the window is too narrow (SetSqueeze), instead of wrapping.
public sealed class ShrinkBox : Decorator
{
    public static readonly DependencyProperty SettingsKeyProperty = DependencyProperty.Register(
        nameof(SettingsKey), typeof(string), typeof(ShrinkBox), new PropertyMetadata(null, OnSettingsKeyChanged));

    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.Register(
        nameof(Surface), typeof(Brush), typeof(ShrinkBox), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>The narrowest the handle can make it.</summary>
    public const double MinimumWidth = 40;

    private const double Fade = 16;

    private double? limit;
    private double? squeeze;
    private double offset;
    private double natural;

    // The fade is painted on top of the content in the bar's colour (Surface), not made with an OpacityMask:
    // a mask renders the content through an intermediate surface, and the chips came out smeared there.
    private readonly FadeVisual fadeLayer = new();

    public ShrinkBox()
    {
        // A transparent background: the wheel works on the gaps between chips too.
        Background = Brushes.Transparent;
        AddVisualChild(fadeLayer);
    }

    protected override int VisualChildrenCount => (Child is null ? 0 : 1) + 1;

    protected override Visual GetVisualChild(int index) => Child is not null && index == 0 ? Child : fadeLayer;

    public Brush Background { get; }

    /// <summary>The colour behind the box, the one the fade blends into.</summary>
    public Brush? Surface { get => (Brush?)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }

    public string? SettingsKey { get => (string?)GetValue(SettingsKeyProperty); set => SetValue(SettingsKeyProperty, value); }

    /// <summary>The width of the whole content, what the box shows when it has no limit.</summary>
    public double NaturalWidth => natural;

    /// <summary>
    /// Narrows the box to <paramref name="width"/> (at least <see cref="MinimumWidth"/>); a width that
    /// reaches the content, or null, takes the limit away. With <paramref name="save"/> the choice is kept.
    /// </summary>
    public void SetLimit(double? width, bool save)
    {
        limit = width is { } value && value < natural ? Math.Max(MinimumWidth, value) : null;
        InvalidateMeasure();
        if (save)
        {
            SaveLimit();
        }
    }

    /// <summary>The width the person chose with the handle, or the whole content without a choice.</summary>
    public double PreferredWidth => limit is { } value ? Math.Min(natural, value) : natural;

    /// <summary>
    /// A narrower width imposed by the room left in the bar (not saved: it goes away when the window
    /// widens); null when the box can have its preferred width. Never below <see cref="MinimumWidth"/>.
    /// </summary>
    public void SetSqueeze(double? width)
    {
        var value = width is { } w ? Math.Max(MinimumWidth, w) : (double?)null;
        if (Nullable.Equals(value, squeeze) || (value is { } a && squeeze is { } b && Math.Abs(a - b) < 0.5))
        {
            return;
        }

        squeeze = value;
        InvalidateMeasure();
    }

    /// <summary>Keeps the current limit (none: full width) for the next start.</summary>
    public void SaveLimit()
    {
        if (SettingsKey is { } key)
        {
            AppSettings.Current.SetSectionWidth(key, limit);
        }
    }

    private static void OnSettingsKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (ShrinkBox)d;
        box.limit = e.NewValue is string key ? AppSettings.Current.SectionWidth(key) : null;
        box.InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null)
        {
            return default;
        }

        Child.Measure(new Size(double.PositiveInfinity, constraint.Height));
        natural = Child.DesiredSize.Width;
        var width = squeeze is { } value ? Math.Min(PreferredWidth, value) : PreferredWidth;
        return new Size(width, Child.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        if (Child is null)
        {
            return arrangeSize;
        }

        offset = Math.Clamp(offset, 0, Math.Max(0, natural - arrangeSize.Width));
        Child.Arrange(new Rect(-offset, 0, natural, arrangeSize.Height));
        UpdateMask(arrangeSize.Width);
        return arrangeSize;
    }

    // Only the sides are cut: badges, lips and the hover zoom of the buttons still overflow above and below.
    protected override Geometry? GetLayoutClip(Size layoutSlotSize)
        => natural > RenderSize.Width + 0.5 ? new RectangleGeometry(new Rect(0, -40, RenderSize.Width, RenderSize.Height + 80)) : null;

    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Background, null, new Rect(RenderSize));

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var hidden = natural - RenderSize.Width;
        if (hidden <= 0.5)
        {
            return;
        }

        offset = Math.Clamp(offset - e.Delta / 3.0, 0, hidden);
        InvalidateArrange();
        e.Handled = true;
    }

    // The side where something is hidden fades into the bar over Fade px.
    private void UpdateMask(double width)
    {
        var hiddenLeft = offset > 0.5;
        var hiddenRight = natural - offset - width > 0.5;
        using var dc = fadeLayer.RenderOpen();
        if (!hiddenLeft && !hiddenRight)
        {
            return;
        }

        // The surface is painted through a mask instead of being read into a gradient: it is a live
        // brush, and the fade follows it while it animates.
        var fade = Math.Min(Fade, width);
        if (hiddenLeft)
        {
            Paint(new Rect(0, 0, fade, RenderSize.Height), Colors.Black, Colors.Transparent);
        }

        if (hiddenRight)
        {
            Paint(new Rect(width - fade, 0, fade, RenderSize.Height), Colors.Transparent, Colors.Black);
        }

        void Paint(Rect area, Color left, Color right)
        {
            dc.PushOpacityMask(new LinearGradientBrush(left, right, 0));
            dc.DrawRectangle(Surface, null, area);
            dc.Pop();
        }
    }

    // Painted over the content but transparent to the mouse: the chips under the fade stay clickable.
    private sealed class FadeVisual : DrawingVisual
    {
        protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) => null;

        protected override GeometryHitTestResult? HitTestCore(GeometryHitTestParameters hitTestParameters) => null;
    }}

// The dotted separator of the top bar as a handle: dragging it narrows or widens the ShrinkBox on its
// left (Target), up to the whole content; a double click gives the box back its full width.
public static class ShrinkGrip
{
    public static readonly DependencyProperty TargetProperty = DependencyProperty.RegisterAttached(
        "Target", typeof(ShrinkBox), typeof(ShrinkGrip), new PropertyMetadata(null, OnTargetChanged));

    private static readonly DependencyProperty DragProperty = DependencyProperty.RegisterAttached(
        "Drag", typeof(DragState), typeof(ShrinkGrip), new PropertyMetadata(null));

    public static ShrinkBox? GetTarget(DependencyObject element) => (ShrinkBox?)element.GetValue(TargetProperty);

    public static void SetTarget(DependencyObject element, ShrinkBox? value) => element.SetValue(TargetProperty, value);

    private static void OnTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement grip || e.OldValue is not null)
        {
            return;
        }

        grip.Cursor = Cursors.SizeWE;
        grip.MouseLeftButtonDown += (_, args) =>
        {
            if (GetTarget(grip) is not { } box)
            {
                return;
            }

            if (args.ClickCount == 2)
            {
                box.SetLimit(null, save: true);
                args.Handled = true;
                return;
            }

            grip.SetValue(DragProperty, new DragState(args.GetPosition(null).X, box.ActualWidth));
            grip.CaptureMouse();
            args.Handled = true;
        };
        grip.MouseMove += (_, args) =>
        {
            if (grip.GetValue(DragProperty) is DragState drag && GetTarget(grip) is { } box)
            {
                box.SetLimit(drag.StartWidth + args.GetPosition(null).X - drag.StartX, save: false);
            }
        };
        grip.MouseLeftButtonUp += (_, _) => EndDrag(grip, save: true);
        grip.LostMouseCapture += (_, _) => EndDrag(grip, save: true);
    }

    private static void EndDrag(FrameworkElement grip, bool save)
    {
        if (grip.GetValue(DragProperty) is not DragState)
        {
            return;
        }

        grip.ClearValue(DragProperty);
        grip.ReleaseMouseCapture();
        if (save)
        {
            GetTarget(grip)?.SaveLimit();
        }
    }

    private sealed record DragState(double StartX, double StartWidth);
}
