using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Soffritto.Desktop;

/// <summary>
/// Where the floating panels live: each one opens in the centre at its initial size, can be dragged by
/// its background or its header (<see cref="IsHandleProperty"/>) and resized from edges and corners.
/// Place and size last until it closes: <see cref="Reset"/>, called at every opening, puts them back.
/// A panel can also shrink to a small square (<see cref="Minimize"/>): the squares sit side by side in the
/// bottom right corner, see-through until the mouse is over them, and a click asks to restore the panel.
/// The host has no background, so the clicks outside the panels reach what lies beneath.
/// </summary>
public sealed class FloatingHost : Panel
{
    // Free space around a panel at its initial size, in a window too small for it.
    private const double Edge = 16;

    // The strip along the border that resizes, and the side of the corners that resize both ways. The
    // strip stays off the scroll bars, which sit 4 px from the border.
    private const double Strip = 5;
    private const double Corner = 16;

    // What stays inside the window of a panel dragged away: enough header to take it back.
    private const double ReachableWidth = 160;
    private const double ReachableHeight = 60;

    // A small square is laid out once at its size under the mouse and only scaled down when the mouse is
    // elsewhere: what it contains never lays out again while it grows and shrinks.
    private const double MiniSide = 168;
    private const double MiniHoverSide = 420;
    private const double MiniOpacity = 0.8;
    private const double MiniEdge = 24;
    private const double MiniGap = 10;

    private static readonly DependencyPropertyKey IsMiniPropertyKey = DependencyProperty.RegisterAttachedReadOnly(
        "IsMini", typeof(bool), typeof(FloatingHost), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>True on a panel reduced to a small square and on everything inside it: the Panel* styles and HideWhenMini follow it.</summary>
    public static readonly DependencyProperty IsMiniProperty = IsMiniPropertyKey.DependencyProperty;

    private static readonly DependencyProperty MiniScaleProperty = DependencyProperty.RegisterAttached(
        "MiniScale", typeof(double), typeof(FloatingHost), new PropertyMetadata(1.0, OnMiniScaleChanged));

    /// <summary>The width at opening.</summary>
    public static readonly DependencyProperty InitialWidthProperty = DependencyProperty.RegisterAttached(
        "InitialWidth", typeof(double), typeof(FloatingHost), new PropertyMetadata(600.0));

    /// <summary>The height at opening; without it the panel is as tall as its content.</summary>
    public static readonly DependencyProperty InitialHeightProperty = DependencyProperty.RegisterAttached(
        "InitialHeight", typeof(double), typeof(FloatingHost), new PropertyMetadata(double.NaN));

    /// <summary>False for a panel whose content has nothing to gain from more room. The limits are MinWidth and MinHeight.</summary>
    public static readonly DependencyProperty CanResizeProperty = DependencyProperty.RegisterAttached(
        "CanResize", typeof(bool), typeof(FloatingHost), new PropertyMetadata(true));

    /// <summary>On a panel's header: its texts drag the panel too; its buttons keep their click.</summary>
    public static readonly DependencyProperty IsHandleProperty = DependencyProperty.RegisterAttached(
        "IsHandle", typeof(bool), typeof(FloatingHost), new PropertyMetadata(false));

    /// <summary>On the header's button that shrinks the panel (style ShrinkButton): its click becomes <see cref="MinimizeRequested"/>.</summary>
    public static readonly DependencyProperty IsShrinkButtonProperty = DependencyProperty.RegisterAttached(
        "IsShrinkButton", typeof(bool), typeof(FloatingHost), new PropertyMetadata(false));

    private static readonly DependencyProperty PlacementProperty = DependencyProperty.RegisterAttached(
        "Placement", typeof(Placement), typeof(FloatingHost), new PropertyMetadata(Placement.Initial));

    // In the order they were reduced: the first one sits in the corner.
    private readonly List<FrameworkElement> minis = [];
    private Drag? drag;

    public FloatingHost()
    {
        // Edges first, before the content under them; the move last, only if nobody took the click.
        PreviewMouseLeftButtonDown += OnPreviewDown;
        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += (_, _) => End();
        LostMouseCapture += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, this))
            {
                drag = null;
            }
        };
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnButtonClick));
        AddHandler(Mouse.QueryCursorEvent, new QueryCursorEventHandler(OnQueryCursor), handledEventsToo: true);
    }

    [Flags]
    private enum Sides
    {
        None = 0,
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8,
    }

    public static double GetInitialWidth(DependencyObject element) => (double)element.GetValue(InitialWidthProperty);

    public static void SetInitialWidth(DependencyObject element, double value) => element.SetValue(InitialWidthProperty, value);

    public static double GetInitialHeight(DependencyObject element) => (double)element.GetValue(InitialHeightProperty);

    public static void SetInitialHeight(DependencyObject element, double value) => element.SetValue(InitialHeightProperty, value);

    public static bool GetCanResize(DependencyObject element) => (bool)element.GetValue(CanResizeProperty);

    public static void SetCanResize(DependencyObject element, bool value) => element.SetValue(CanResizeProperty, value);

    public static bool GetIsHandle(DependencyObject element) => (bool)element.GetValue(IsHandleProperty);

    public static void SetIsHandle(DependencyObject element, bool value) => element.SetValue(IsHandleProperty, value);

    public static bool GetIsShrinkButton(DependencyObject element) => (bool)element.GetValue(IsShrinkButtonProperty);

    public static void SetIsShrinkButton(DependencyObject element, bool value) => element.SetValue(IsShrinkButtonProperty, value);

    public static bool GetIsMini(DependencyObject element) => (bool)element.GetValue(IsMiniProperty);

    /// <summary>A click on a panel's shrink button: the window calls <see cref="Minimize"/>.</summary>
    public event Action<FrameworkElement>? MinimizeRequested;

    /// <summary>A click on a small square: the window restores the panel, closing the one that is open.</summary>
    public event Action<FrameworkElement>? RestoreRequested;

    /// <summary>True with the mouse over one of the small squares.</summary>
    public bool IsMouseOverMini => minis.Exists(p => p.IsMouseOver);

    /// <summary>Reduces an open panel to a small square. Place and size stay stored for <see cref="Restore"/>.</summary>
    public void Minimize(FrameworkElement panel)
    {
        if (minis.Contains(panel))
        {
            return;
        }

        minis.Add(panel);
        panel.SetValue(IsMiniPropertyKey, true);
        panel.RenderTransformOrigin = new Point(1, 1);
        panel.RenderTransform = new ScaleTransform();
        panel.MouseEnter += OnMiniHover;
        panel.MouseLeave += OnMiniHover;
        SetZIndex(panel, -1);
        InvalidateMeasure();
        ShowMini(panel, TimeSpan.Zero);
        panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, MiniOpacity, TimeSpan.FromMilliseconds(180)));
    }

    /// <summary>Back to a normal panel, where it was. The caller sets transform and opacity again.</summary>
    public void Restore(FrameworkElement panel)
    {
        if (!minis.Remove(panel))
        {
            return;
        }

        panel.MouseEnter -= OnMiniHover;
        panel.MouseLeave -= OnMiniHover;
        panel.BeginAnimation(MiniScaleProperty, null);
        panel.ClearValue(IsMiniPropertyKey);
        panel.ClearValue(ZIndexProperty);
        InvalidateMeasure();
    }

    private static double MiniLayoutSide(FrameworkElement panel) => Math.Max(MiniHoverSide, Math.Max(panel.MinWidth, panel.MinHeight));

    private static void OnMiniHover(object sender, MouseEventArgs e) => ShowMini((FrameworkElement)sender, TimeSpan.FromMilliseconds(180));

    private static void ShowMini(FrameworkElement panel, TimeSpan time)
    {
        var side = panel.IsMouseOver ? MiniHoverSide : MiniSide;
        panel.BeginAnimation(MiniScaleProperty, Motion.To(side / MiniLayoutSide(panel), time));
        panel.BeginAnimation(OpacityProperty, Motion.To(panel.IsMouseOver ? 1 : MiniOpacity, time));
    }

    private static void OnMiniScaleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var panel = (FrameworkElement)d;
        if (GetIsMini(panel) && panel.RenderTransform is ScaleTransform scale)
        {
            scale.ScaleX = scale.ScaleY = (double)e.NewValue;

            // The squares on its left make room.
            (VisualTreeHelper.GetParent(panel) as FloatingHost)?.InvalidateArrange();
        }
    }

    /// <summary>Back to the centre at the initial size.</summary>
    public static void Reset(FrameworkElement panel) => Place(panel, Placement.Initial);

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (FrameworkElement panel in InternalChildren)
        {
            if (GetIsMini(panel))
            {
                panel.Measure(new Size(MiniLayoutSide(panel), MiniLayoutSide(panel)));
                continue;
            }

            var size = SizeOf(panel, availableSize);
            panel.Measure(new Size(size.Width, double.IsNaN(size.Height) ? Math.Max(0, availableSize.Height - (2 * Edge)) : size.Height));
        }

        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Each one is scaled around its bottom right corner, so growing it never moves that corner.
        var right = finalSize.Width - MiniEdge;
        foreach (var panel in minis)
        {
            var side = MiniLayoutSide(panel);
            panel.Arrange(new Rect(right - side, finalSize.Height - MiniEdge - side, side, side));
            right -= (side * (double)panel.GetValue(MiniScaleProperty)) + MiniGap;
        }

        foreach (FrameworkElement panel in InternalChildren)
        {
            if (GetIsMini(panel))
            {
                continue;
            }

            var size = SizeOf(panel, finalSize);
            var height = double.IsNaN(size.Height) ? panel.DesiredSize.Height : size.Height;
            var place = ((Placement)panel.GetValue(PlacementProperty)).Position is { } position
                ? new Point(
                    Math.Clamp(position.X, Math.Min(0, ReachableWidth - size.Width), Math.Max(0, finalSize.Width - ReachableWidth)),
                    Math.Clamp(position.Y, 0, Math.Max(0, finalSize.Height - ReachableHeight)))
                : new Point((finalSize.Width - size.Width) / 2, (finalSize.Height - height) / 2);
            panel.Arrange(new Rect(place, new Size(size.Width, height)));
        }

        return finalSize;
    }

    // A size chosen by hand can fill the window; the initial one keeps some air around.
    private static Size SizeOf(FrameworkElement panel, Size available)
    {
        var placement = (Placement)panel.GetValue(PlacementProperty);
        var width = placement.Width is { } w ? Math.Min(w, available.Width) : Math.Min(GetInitialWidth(panel), available.Width - (2 * Edge));
        var height = placement.Height is { } h ? Math.Min(h, available.Height) : Math.Min(GetInitialHeight(panel), available.Height - (2 * Edge));
        return new Size(Math.Max(0, width), double.IsNaN(height) ? height : Math.Max(0, height));
    }

    private static void Place(FrameworkElement panel, Placement placement)
    {
        panel.SetValue(PlacementProperty, placement);
        (VisualTreeHelper.GetParent(panel) as FloatingHost)?.InvalidateMeasure();
    }

    private void OnButtonClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is Visual button && GetIsShrinkButton(button)
            && InternalChildren.OfType<FrameworkElement>().FirstOrDefault(p => p.IsAncestorOf(button)) is { } panel)
        {
            e.Handled = true;
            MinimizeRequested?.Invoke(panel);
        }
    }

    private void OnPreviewDown(object sender, MouseButtonEventArgs e)
    {
        if (PanelUnderMouse() is { } mini && GetIsMini(mini))
        {
            e.Handled = true;
            RestoreRequested?.Invoke(mini);
            return;
        }

        if (PanelUnderMouse() is { } panel && SidesAt(panel, e.GetPosition(panel)) is var sides and not Sides.None)
        {
            e.Handled = Begin(panel, sides, e);
        }
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (PanelUnderMouse() is { } panel && IsHandleOf(panel, e.OriginalSource as DependencyObject))
        {
            e.Handled = Begin(panel, Sides.None, e);
        }
    }

    private bool Begin(FrameworkElement panel, Sides sides, MouseEventArgs e)
    {
        if (!CaptureMouse())
        {
            return false;
        }

        drag = new Drag(panel, sides, e.GetPosition(this), new Rect(panel.TranslatePoint(default, this), panel.RenderSize));
        return true;
    }

    private void End()
    {
        if (drag is not null)
        {
            ReleaseMouseCapture();
        }
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (drag is not { } current)
        {
            return;
        }

        var moved = e.GetPosition(this) - current.Start;
        var (panel, sides, from) = (current.Panel, current.Sides, current.Bounds);
        var placement = (Placement)panel.GetValue(PlacementProperty);
        if (sides == Sides.None)
        {
            Place(panel, placement with { Position = from.TopLeft + moved });
            return;
        }

        // The opposite side stays where it is, and the side being dragged stops at the window's edge.
        var (left, top, right, bottom) = (from.Left, from.Top, from.Right, from.Bottom);
        if (sides.HasFlag(Sides.Left))
        {
            left = Math.Min(Math.Max(left + moved.X, Math.Min(0, left)), right - panel.MinWidth);
        }

        if (sides.HasFlag(Sides.Right))
        {
            right = Math.Max(Math.Min(right + moved.X, Math.Max(ActualWidth, right)), left + panel.MinWidth);
        }

        if (sides.HasFlag(Sides.Top))
        {
            top = Math.Min(Math.Max(top + moved.Y, 0), bottom - panel.MinHeight);
        }

        if (sides.HasFlag(Sides.Bottom))
        {
            bottom = Math.Max(Math.Min(bottom + moved.Y, Math.Max(ActualHeight, bottom)), top + panel.MinHeight);
        }

        // Only the size being changed becomes fixed: a panel as tall as its content stays so when widened.
        Place(panel, new Placement(
            new Point(left, top),
            (sides & (Sides.Left | Sides.Right)) != 0 ? right - left : placement.Width,
            (sides & (Sides.Top | Sides.Bottom)) != 0 ? bottom - top : placement.Height));
    }

    private void OnQueryCursor(object sender, QueryCursorEventArgs e)
    {
        var panel = PanelUnderMouse();
        if (panel is not null && GetIsMini(panel))
        {
            e.Cursor = Cursors.Hand;
            e.Handled = true;
            return;
        }

        var sides = drag?.Sides ?? (panel is null ? Sides.None : SidesAt(panel, e.GetPosition(panel)));
        var moves = drag is not null || (panel is not null && IsHandleOf(panel, e.OriginalSource as DependencyObject));
        Cursor? cursor = sides switch
        {
            Sides.Left or Sides.Right => Cursors.SizeWE,
            Sides.Top or Sides.Bottom => Cursors.SizeNS,
            Sides.Left | Sides.Top or Sides.Right | Sides.Bottom => Cursors.SizeNWSE,
            Sides.Right | Sides.Top or Sides.Left | Sides.Bottom => Cursors.SizeNESW,
            _ => moves ? Cursors.SizeAll : null,
        };

        if (cursor is not null)
        {
            e.Cursor = cursor;
            e.Handled = true;
        }
    }

    private FrameworkElement? PanelUnderMouse() => InternalChildren.OfType<FrameworkElement>().FirstOrDefault(p => p.IsMouseOver);

    private static Sides SidesAt(FrameworkElement panel, Point point)
    {
        if (!GetCanResize(panel))
        {
            return Sides.None;
        }

        var (toRight, toBottom) = (panel.ActualWidth - point.X, panel.ActualHeight - point.Y);
        var horizontal = Near(point.X, toRight, Corner, Sides.Left, Sides.Right);
        var vertical = Near(point.Y, toBottom, Corner, Sides.Top, Sides.Bottom);
        return horizontal != Sides.None && vertical != Sides.None
            ? horizontal | vertical
            : Near(point.X, toRight, Strip, Sides.Left, Sides.Right) | Near(point.Y, toBottom, Strip, Sides.Top, Sides.Bottom);

        static Sides Near(double before, double after, double within, Sides first, Sides last)
            => before <= within ? first : after <= within ? last : Sides.None;
    }

    // The page behind the content is the panel's empty space; the header's buttons keep their click and
    // their cursor. A text's Run is not in the visual tree.
    private static bool IsHandleOf(FrameworkElement panel, DependencyObject? source)
    {
        for (var element = source; element is not null && !ReferenceEquals(element, panel);
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element is ButtonBase)
            {
                return false;
            }

            if (element is PanelPage || GetIsHandle(element))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What the user changed since the opening; null where the initial value still holds.</summary>
    private sealed record Placement(Point? Position, double? Width, double? Height)
    {
        public static readonly Placement Initial = new(null, null, null);
    }

    private sealed record Drag(FrameworkElement Panel, Sides Sides, Point Start, Rect Bounds);
}
