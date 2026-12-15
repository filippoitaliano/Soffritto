using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>
/// The edges of a scrolling area (ScrollViewer style in App.xaml): content that continues beyond
/// an edge dissolves over <see cref="Size"/> pixels instead of being cut flat, so cards and borders
/// cut by the viewport do not leave a hard line. The fade grows with the offset, so at the start of
/// the scroll it appears gradually, and an edge with nothing beyond it stays sharp.
/// </summary>
public static class ScrollEdgeFade
{
    private const double Size = 24;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ScrollEdgeFade), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        // Text boxes scroll their own text: a faded caret or selection would look like a glitch.
        if (d is not ScrollViewer viewer || viewer.TemplatedParent is TextBoxBase)
        {
            return;
        }

        // The style turns it on for every area before an area's own False arrives: the handler has to come off.
        viewer.ScrollChanged -= OnScrollChanged;
        if (e.NewValue is true)
        {
            viewer.ScrollChanged += OnScrollChanged;
        }
    }

    // ScrollChanged bubbles: an area inside this one raises it here too.
    private static void OnScrollChanged(object sender, ScrollChangedEventArgs e) => Update((ScrollViewer)sender);

    private static void Update(ScrollViewer viewer)
    {
        if (viewer.Template?.FindName("PART_ScrollContentPresenter", viewer) is not FrameworkElement presenter
            || viewer.Template.FindName("HorizontalFade", viewer) is not UIElement horizontal)
        {
            return;
        }

        presenter.OpacityMask = Mask(new Point(0, presenter.ActualHeight), viewer.VerticalOffset, viewer.ScrollableHeight, presenter.ActualHeight);
        horizontal.OpacityMask = Mask(new Point(presenter.ActualWidth, 0), viewer.HorizontalOffset, viewer.ScrollableWidth, presenter.ActualWidth);
    }

    // Absolute coordinates: relative ones would follow the bounds of the whole content, not the viewport.
    private static Brush? Mask(Point end, double offset, double scrollable, double length)
    {
        if (length <= 0)
        {
            return null;
        }

        var before = Math.Min(Math.Max(offset, 0), Size) / length;
        var after = Math.Min(Math.Max(scrollable - offset, 0), Size) / length;
        if (before <= 0 && after <= 0)
        {
            return null;
        }

        var mask = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 0),
            EndPoint = end,
            GradientStops =
            {
                new GradientStop(Colors.Transparent, 0),
                new GradientStop(Colors.Black, before),
                new GradientStop(Colors.Black, 1 - after),
                new GradientStop(Colors.Transparent, 1),
            },
        };
        mask.Freeze();
        return mask;
    }
}
