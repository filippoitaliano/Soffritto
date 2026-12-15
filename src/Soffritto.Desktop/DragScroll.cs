using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>
/// Scrolls an area on both axes by dragging its background with the left button, like a map. Only
/// the empty space starts the drag, and it needs a background (Transparent is enough) to be hit:
/// whatever sits on top keeps its own clicks and text selection.
/// </summary>
public static class DragScroll
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(DragScroll), new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty DragProperty = DependencyProperty.RegisterAttached(
        "Drag", typeof(Drag), typeof(DragScroll));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer)
        {
            return;
        }

        viewer.PreviewMouseLeftButtonDown -= OnDown;
        viewer.PreviewMouseMove -= OnMove;
        viewer.PreviewMouseLeftButtonUp -= OnUp;
        viewer.LostMouseCapture -= OnLostCapture;
        if (e.NewValue is true)
        {
            viewer.PreviewMouseLeftButtonDown += OnDown;
            viewer.PreviewMouseMove += OnMove;
            viewer.PreviewMouseLeftButtonUp += OnUp;
            viewer.LostMouseCapture += OnLostCapture;
        }
    }

    private static void OnDown(object sender, MouseButtonEventArgs e)
    {
        // The background belongs to the root of the template: cards and scrollbars are hit before it.
        var viewer = (ScrollViewer)sender;
        if (VisualTreeHelper.GetChildrenCount(viewer) == 0
            || !ReferenceEquals(e.OriginalSource, VisualTreeHelper.GetChild(viewer, 0))
            || (viewer.ScrollableWidth <= 0 && viewer.ScrollableHeight <= 0)
            || !viewer.CaptureMouse())
        {
            return;
        }

        viewer.SetValue(DragProperty, new Drag(e.GetPosition(viewer), viewer.HorizontalOffset, viewer.VerticalOffset));
        viewer.Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    private static void OnMove(object sender, MouseEventArgs e)
    {
        var viewer = (ScrollViewer)sender;
        if (viewer.GetValue(DragProperty) is not Drag drag)
        {
            return;
        }

        var moved = e.GetPosition(viewer) - drag.Start;
        viewer.ScrollToHorizontalOffset(drag.Horizontal - moved.X);
        viewer.ScrollToVerticalOffset(drag.Vertical - moved.Y);
        e.Handled = true;
    }

    private static void OnUp(object sender, MouseButtonEventArgs e)
    {
        var viewer = (ScrollViewer)sender;
        if (viewer.GetValue(DragProperty) is Drag)
        {
            viewer.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    // Also when the capture is taken away (Alt+Tab, a dialog): the drag never stays stuck. The event
    // bubbles up from the controls inside too, which have nothing to do with the drag.
    private static void OnLostCapture(object sender, MouseEventArgs e)
    {
        var viewer = (ScrollViewer)sender;
        if (ReferenceEquals(e.OriginalSource, viewer))
        {
            viewer.ClearValue(DragProperty);
            viewer.ClearValue(FrameworkElement.CursorProperty);
        }
    }

    private sealed record Drag(Point Start, double Horizontal, double Vertical);
}
