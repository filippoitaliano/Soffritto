using System.Windows;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>
/// What a button adds to the standard one: its icon, for every button style (IconButton, TextButton, AppButton
/// and LaneActionButton), and the label of the header's app row (AppButton style), whose pill colour
/// lives in the Tag.
/// </summary>
public static class AppButton
{
    /// <summary>The icon, by name: the button's template draws it (<see cref="Desktop.Icon"/>), before the text if there is one.</summary>
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(IconName), typeof(AppButton), new PropertyMetadata(IconName.None));

    public static IconName GetIcon(DependencyObject element) => (IconName)element.GetValue(IconProperty);

    public static void SetIcon(DependencyObject element, IconName value) => element.SetValue(IconProperty, value);

    /// <summary>The size of the icon in the AppButton style, whose TV variant has its own.</summary>
    public static readonly DependencyProperty IconSizeProperty = DependencyProperty.RegisterAttached(
        "IconSize", typeof(double), typeof(AppButton), new PropertyMetadata(16.0));

    public static double GetIconSize(DependencyObject element) => (double)element.GetValue(IconSizeProperty);

    public static void SetIconSize(DependencyObject element, double value) => element.SetValue(IconSizeProperty, value);

    public static readonly DependencyProperty LabelProperty = DependencyProperty.RegisterAttached(
        "Label", typeof(string), typeof(AppButton), new PropertyMetadata(string.Empty));

    public static string GetLabel(DependencyObject element) => (string)element.GetValue(LabelProperty);

    public static void SetLabel(DependencyObject element, string value) => element.SetValue(LabelProperty, value);

    /// <summary>The number in the blue badge on the icon; empty means no badge.</summary>
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.RegisterAttached(
        "Badge", typeof(string), typeof(AppButton), new PropertyMetadata(string.Empty));

    public static string GetBadge(DependencyObject element) => (string)element.GetValue(BadgeProperty);

    public static void SetBadge(DependencyObject element, string value) => element.SetValue(BadgeProperty, value);

    /// <summary>The light over a small button (IconButton) under the mouse, translucent.</summary>
    public static readonly DependencyProperty GlowProperty = DependencyProperty.RegisterAttached(
        "Glow", typeof(Brush), typeof(AppButton), new PropertyMetadata(null));

    public static Brush? GetGlow(DependencyObject element) => (Brush?)element.GetValue(GlowProperty);

    public static void SetGlow(DependencyObject element, Brush? value) => element.SetValue(GlowProperty, value);
}
