using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Soffritto.Desktop;

/// <summary>
/// Eased changes for the templates in App.xaml: a trigger sets the value to reach with a plain Setter
/// and the element gets there smoothly from wherever it is, both when the trigger starts and when it
/// ends. Buttons have their own states on top of this (<see cref="ButtonMotion"/>).
/// </summary>
public static class Motion
{
    private static readonly TimeSpan Time = TimeSpan.FromMilliseconds(180);
    private static readonly IEasingFunction Ease = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });

    /// <summary>The opacity to reach, in place of UIElement.Opacity.</summary>
    public static readonly DependencyProperty OpacityProperty = DependencyProperty.RegisterAttached(
        "Opacity", typeof(double), typeof(Motion), new PropertyMetadata(double.NaN, OnOpacityChanged));

    /// <summary>The rotation to reach, in degrees, around RenderTransformOrigin.</summary>
    public static readonly DependencyProperty AngleProperty = DependencyProperty.RegisterAttached(
        "Angle", typeof(double), typeof(Motion), new PropertyMetadata(0.0, OnAngleChanged));

    /// <summary>On a Popup: the content slides down into place while PopupAnimation="Fade" makes it appear.</summary>
    public static readonly DependencyProperty DropsProperty = DependencyProperty.RegisterAttached(
        "Drops", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnDropsChanged));

    public static double GetOpacity(DependencyObject element) => (double)element.GetValue(OpacityProperty);

    public static void SetOpacity(DependencyObject element, double value) => element.SetValue(OpacityProperty, value);

    public static double GetAngle(DependencyObject element) => (double)element.GetValue(AngleProperty);

    public static void SetAngle(DependencyObject element, double value) => element.SetValue(AngleProperty, value);

    public static bool GetDrops(DependencyObject element) => (bool)element.GetValue(DropsProperty);

    public static void SetDrops(DependencyObject element, bool value) => element.SetValue(DropsProperty, value);

    /// <summary>An eased animation from the current value; immediate when Windows' animations are off.</summary>
    internal static DoubleAnimation To(double value, TimeSpan time)
    {
        var animation = new DoubleAnimation(value, SystemParameters.ClientAreaAnimation ? time : TimeSpan.Zero) { EasingFunction = Ease };
        animation.Freeze();
        return animation;
    }

    // An element not on screen yet takes its value at once: only changes are animated.
    private static TimeSpan TimeFor(DependencyObject d) => d is FrameworkElement { IsLoaded: true } ? Time : TimeSpan.Zero;

    private static void OnOpacityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is UIElement element && e.NewValue is double value and not double.NaN)
        {
            element.BeginAnimation(UIElement.OpacityProperty, To(value, TimeFor(d)));
        }
    }

    private static void OnAngleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
        {
            return;
        }

        if (element.RenderTransform is not RotateTransform { IsFrozen: false } rotation)
        {
            element.RenderTransform = rotation = new RotateTransform();
        }

        rotation.BeginAnimation(RotateTransform.AngleProperty, To((double)e.NewValue, TimeFor(d)));
    }

    private static void OnDropsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Popup popup)
        {
            return;
        }

        popup.Opened -= OnOpened;
        if ((bool)e.NewValue)
        {
            popup.Opened += OnOpened;
        }
    }

    private static void OnOpened(object? sender, EventArgs e)
    {
        if (sender is Popup { Child: { } child })
        {
            var shift = new TranslateTransform(0, SystemParameters.ClientAreaAnimation ? -8 : 0);
            child.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.YProperty, To(0, Time + TimeSpan.FromMilliseconds(40)));
        }
    }

    private static IEasingFunction Frozen(EasingFunctionBase ease)
    {
        ease.Freeze();
        return ease;
    }
}
