using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Soffritto.Desktop;

public enum ButtonState
{
    Rest,
    Hover,
    Pressed,
}

/// <summary>
/// The motion of the buttons (IconButton, AppButton and LaneActionButton templates in App.xaml). The
/// template's triggers only set <see cref="StateProperty"/> on its root; here the root scales and the
/// “Veil” (hover light), “Press” (pressed shade) and “Glyph” (dimmed at rest) parts fade, whichever the
/// template has, all with the same ease. There is one
/// animation per property and it starts from the current value, so a quick pass of the mouse or a
/// click halfway through turns around smoothly instead of jumping.
/// </summary>
public static class ButtonMotion
{
    /// <summary>What the mouse is doing to the button.</summary>
    public static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(ButtonState), typeof(ButtonMotion), new PropertyMetadata(ButtonState.Rest, OnStateChanged));

    /// <summary>The root's scale under the mouse; pressed it shrinks by the same amount. 1 keeps it still.</summary>
    public static readonly DependencyProperty HoverScaleProperty = DependencyProperty.RegisterAttached(
        "HoverScale", typeof(double), typeof(ButtonMotion), new PropertyMetadata(1.0));

    public static ButtonState GetState(DependencyObject element) => (ButtonState)element.GetValue(StateProperty);

    public static void SetState(DependencyObject element, ButtonState value) => element.SetValue(StateProperty, value);

    public static double GetHoverScale(DependencyObject element) => (double)element.GetValue(HoverScaleProperty);

    public static void SetHoverScale(DependencyObject element, double value) => element.SetValue(HoverScaleProperty, value);

    private static void OnStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement { TemplatedParent: Control { Template: { } template } button } root)
        {
            return;
        }

        var state = (ButtonState)e.NewValue;
        var time = TimeSpan.FromMilliseconds(state switch
        {
            ButtonState.Pressed => 110,
            ButtonState.Hover => 200,
            _ => 260,
        });

        var hover = GetHoverScale(root);
        if (hover != 1)
        {
            if (root.RenderTransform is not ScaleTransform { IsFrozen: false } scale)
            {
                root.RenderTransform = scale = new ScaleTransform(1, 1);
            }

            var size = state switch
            {
                ButtonState.Hover => hover,
                ButtonState.Pressed => 2 - hover,
                _ => 1,
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(size, time));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(size, time));
        }

        Fade("Veil", state == ButtonState.Rest ? 0 : 1);
        Fade("Press", state == ButtonState.Pressed ? 1 : 0);
        Fade("Glyph", state == ButtonState.Rest ? 0.7 : 1);

        void Fade(string part, double opacity)
            => (template.FindName(part, button) as UIElement)?.BeginAnimation(UIElement.OpacityProperty, Motion.To(opacity, time));
    }
}
