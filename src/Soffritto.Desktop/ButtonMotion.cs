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

    /// <summary>
    /// The root's scale under the mouse; pressed it shrinks by the same amount. 1 keeps it still. The size
    /// reached is rounded to whole pixels on each side, otherwise the edges stay blurred at the end.
    /// </summary>
    public static readonly DependencyProperty HoverScaleProperty = DependencyProperty.RegisterAttached(
        "HoverScale", typeof(double), typeof(ButtonMotion), new PropertyMetadata(1.0));

    /// <summary>
    /// Set on the button: the pixels the template's “Face” gains on each side under the mouse, in place of
    /// following the root's scale. A glyph a few pixels wide is sharp only at a whole size (14 → 16), which
    /// the root's scale alone does not give. 0: the face scales with the root.
    /// </summary>
    public static readonly DependencyProperty FaceGrowthProperty = DependencyProperty.RegisterAttached(
        "FaceGrowth", typeof(double), typeof(ButtonMotion), new PropertyMetadata(0.0));

    public static ButtonState GetState(DependencyObject element) => (ButtonState)element.GetValue(StateProperty);

    public static void SetState(DependencyObject element, ButtonState value) => element.SetValue(StateProperty, value);

    public static double GetHoverScale(DependencyObject element) => (double)element.GetValue(HoverScaleProperty);

    public static void SetHoverScale(DependencyObject element, double value) => element.SetValue(HoverScaleProperty, value);

    public static double GetFaceGrowth(DependencyObject element) => (double)element.GetValue(FaceGrowthProperty);

    public static void SetFaceGrowth(DependencyObject element, double value) => element.SetValue(FaceGrowthProperty, value);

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
            var direction = state switch
            {
                ButtonState.Hover => 1,
                ButtonState.Pressed => -1,
                _ => 0,
            };
            var pixels = VisualTreeHelper.GetDpi(root).DpiScaleX;
            var x = Grown(root.ActualWidth, root.ActualWidth * (hover - 1) / 2);
            var y = Grown(root.ActualHeight, root.ActualHeight * (hover - 1) / 2);
            Scale(root, x, y);

            var growth = GetFaceGrowth(button);
            if (growth > 0 && template.FindName("Face", button) is FrameworkElement face)
            {
                // The face is inside the root: dividing by the root's scale leaves the face's own size.
                Scale(face, Grown(face.ActualWidth, growth) / x, Grown(face.ActualHeight, growth) / y);
            }

            double Grown(double size, double side)
                => size > 0 ? 1 + direction * 2 * Math.Max(1, Math.Round(side * pixels)) / pixels / size : 1;
        }

        Fade("Veil", state == ButtonState.Rest ? 0 : 1);
        Fade("Press", state == ButtonState.Pressed ? 1 : 0);
        Fade("Glyph", state == ButtonState.Rest ? 0.7 : 1);

        void Scale(FrameworkElement part, double x, double y)
        {
            if (part.RenderTransform is not ScaleTransform { IsFrozen: false } scale)
            {
                part.RenderTransform = scale = new ScaleTransform(1, 1);
            }

            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(x, time));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(y, time));
        }

        void Fade(string part, double opacity)
            => (template.FindName(part, button) as UIElement)?.BeginAnimation(UIElement.OpacityProperty, Motion.To(opacity, time));
    }
}
