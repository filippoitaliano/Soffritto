using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>
/// Shift + wheel scrolls sideways (ScrollViewer style in App.xaml), as in browsers. It moves the
/// innermost scrolling area under the mouse that can scroll sideways: the event tunnels from the
/// outer viewers down, so each one acts only if it is that area, before the inner viewers turn the
/// wheel into a vertical scroll.
/// </summary>
public static class ShiftWheelScroll
{
    private const double PixelsPerLine = 16;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ShiftWheelScroll), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ScrollViewer viewer && e.NewValue is true)
        {
            viewer.PreviewMouseWheel += OnPreviewMouseWheel;
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Shift || sender is not ScrollViewer viewer || HorizontalTarget(e.OriginalSource as DependencyObject) != viewer)
        {
            return;
        }

        var step = SystemParameters.WheelScrollLines * PixelsPerLine * e.Delta / Mouse.MouseWheelDeltaForOneLine;
        viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - step);
        e.Handled = true;
    }

    /// <summary>The innermost area around the element that can scroll sideways.</summary>
    internal static ScrollViewer? HorizontalTarget(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is ScrollViewer { ScrollableWidth: > 0 } viewer)
            {
                return viewer;
            }

            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }

        return null;
    }
}
