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
/// The floating panels do not dissolve: their template has the canvas's shadow instead (ScrollEdgeShade).
/// An area that says what it lies on (<see cref="SurfaceProperty"/>) gets the fade painted on top (ScrollEdgeVeil).
/// The others get an opacity mask, fit for plain text only: a mask renders the whole content through an
/// intermediate surface, where thin borders come out doubled or cut and texts lose ClearType.
/// </summary>
public static class ScrollEdgeFade
{
    private const double Size = 24;

    // How far the top and bottom fades go past the content's sides: enough for a button that grows under the
    // mouse, not enough to reach the panel's border.
    private const double Overhang = 6;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ScrollEdgeFade), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    /// <summary>The solid colour behind the area; without it the fade is a mask.</summary>
    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.RegisterAttached(
        "Surface", typeof(Brush), typeof(ScrollEdgeFade), new PropertyMetadata(null));

    public static Brush? GetSurface(DependencyObject element) => (Brush?)element.GetValue(SurfaceProperty);

    public static void SetSurface(DependencyObject element, Brush? value) => element.SetValue(SurfaceProperty, value);

    /// <summary>On a panel's scrolling content (PanelScroll): below it there is a footer, not the paper's rounded edge.</summary>
    public static readonly DependencyProperty EndsAtFooterProperty = DependencyProperty.RegisterAttached(
        "EndsAtFooter", typeof(bool), typeof(ScrollEdgeFade), new PropertyMetadata(false));

    public static bool GetEndsAtFooter(DependencyObject element) => (bool)element.GetValue(EndsAtFooterProperty);

    public static void SetEndsAtFooter(DependencyObject element, bool value) => element.SetValue(EndsAtFooterProperty, value);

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
        if (viewer.Template?.FindName("Shade", viewer) is ScrollEdgeShade shade)
        {
            shade.Show(Edges(viewer));
            return;
        }

        if (viewer.Template?.FindName("PART_ScrollContentPresenter", viewer) is not FrameworkElement presenter
            || viewer.Template.FindName("HorizontalFade", viewer) is not UIElement horizontal)
        {
            return;
        }

        if (GetSurface(viewer) is not null && viewer.Template.FindName("Veil", viewer) is ScrollEdgeVeil veil)
        {
            var margin = (viewer.Content as FrameworkElement)?.Margin ?? default;
            veil.Show(
                Edges(viewer),
                Math.Max(0, margin.Left - Overhang),
                Math.Max(0, margin.Right - Overhang));
            return;
        }

        presenter.OpacityMask = Mask(new Point(0, presenter.ActualHeight), viewer.VerticalOffset, viewer.ScrollableHeight, presenter.ActualHeight);
        horizontal.OpacityMask = Mask(new Point(presenter.ActualWidth, 0), viewer.HorizontalOffset, viewer.ScrollableWidth, presenter.ActualWidth);
    }

    private static Thickness Edges(ScrollViewer viewer) => new(
        Beyond(viewer.HorizontalOffset),
        Beyond(viewer.VerticalOffset),
        Beyond(viewer.ScrollableWidth - viewer.HorizontalOffset),
        Beyond(viewer.ScrollableHeight - viewer.VerticalOffset));

    private static double Beyond(double hidden) => Math.Clamp(hidden, 0, Size);

    // Absolute coordinates: relative ones would follow the bounds of the whole content, not the viewport.
    private static Brush? Mask(Point end, double offset, double scrollable, double length)
    {
        if (length <= 0)
        {
            return null;
        }

        var before = Beyond(offset) / length;
        var after = Beyond(scrollable - offset) / length;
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
