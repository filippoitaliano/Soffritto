using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>The icons of the buttons, by what they show: <see cref="Icon"/> knows how to draw each one.</summary>
public enum IconName
{
    None,
    ArrowRight,
    Bell,
    Check,
    ChevronDown,
    ChevronLeft,
    ChevronRight,
    ChevronUp,
    Code,
    Copy,
    DockRight,
    Expand,
    Fit,
    Float,
    Gamepad,
    GitFetch,
    GitPull,
    Hide,
    Home,
    Minus,
    OpenExternal,
    Package,
    People,
    Play,
    Plus,
    Refresh,
    Restart,
    Save,
    Settings,
    Shrink,
    Stop,
    Terminal,
    Timer,
    Trash,
    Undo,
}

/// <summary>
/// An icon chosen by name. A button only says which one it wants (AppButton.Icon) and its template draws
/// it here, so font, size and position are decided once: 14 px in the 26 px buttons, as on the environment
/// cards. Sizes are even, like the buttons: an odd glyph box lands on half a pixel and layout rounding
/// moves it up and left.
/// </summary>
public sealed class Icon : TextBlock
{
    private static readonly FontFamily Fluent = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily Codicons = new(new Uri("pack://application:,,,/"), "./Fonts/#codicon");

    // Git icons, drawn as in Visual Studio. Codicons leave more air around the drawing: at 16 they look as large as the others at 14.
    private const double CodiconRatio = 16.0 / 14;

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(IconName), typeof(Icon), new PropertyMetadata(IconName.None, OnChanged));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Icon), new PropertyMetadata(14.0, OnChanged));

    public Icon()
    {
        FontWeight = FontWeights.Normal;
        VerticalAlignment = VerticalAlignment.Center;
        Update();
    }

    public IconName Kind { get => (IconName)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    /// <summary>The side of the icon in the Segoe Fluent Icons scale; the other font is brought to match.</summary>
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((Icon)d).Update();

    private void Update()
    {
        var isCodicon = Kind is IconName.GitFetch or IconName.GitPull;
        FontFamily = isCodicon ? Codicons : Fluent;
        FontSize = isCodicon ? Math.Round(Size * CodiconRatio) : Size;
        Text = Glyph(Kind);
        Visibility = Kind == IconName.None ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string Glyph(IconName kind) => kind switch
    {
        IconName.ArrowRight => "\uE72A",
        IconName.Bell => "\uEA8F",
        IconName.Check => "\uE73E",
        IconName.ChevronDown => "\uE70D",
        IconName.ChevronLeft => "\uE76B",
        IconName.ChevronRight => "\uE76C",
        IconName.ChevronUp => "\uE70E",
        IconName.Code => "\uE943",
        IconName.Copy => "\uE8C8",
        IconName.DockRight => "\uE90D",
        IconName.Expand => "\uE740",
        IconName.Fit => "\uE9A6",
        IconName.Float => "\uE923",
        IconName.Gamepad => "\uE7FC",
        IconName.GitFetch => "\uF101",
        IconName.GitPull => "\uEA9A",
        IconName.Hide => "\uED1A",
        IconName.Home => "\uE80F",
        IconName.Minus => "\uE738",
        IconName.OpenExternal => "\uE8A7",
        IconName.Package => "\uE7B8",
        IconName.People => "\uE716",
        IconName.Play => "\uE768",
        IconName.Plus => "\uE710",
        IconName.Refresh => "\uE72C",
        IconName.Restart => "\uE777",
        IconName.Save => "\uE74E",
        IconName.Settings => "\uE713",
        IconName.Shrink => "\uE73F",
        IconName.Stop => "\uE71A",
        IconName.Terminal => "\uE756",
        IconName.Timer => "\uE916",
        IconName.Trash => "\uE74D",
        IconName.Undo => "\uE7A7",
        _ => string.Empty,
    };

    /// <summary>The icon of a glyph that comes from Presentation, which the VSIX shares and has no icon names.</summary>
    public static IconName FromGlyph(string glyph)
        => glyph.Length == 0 ? IconName.None : Enum.GetValues<IconName>().FirstOrDefault(kind => Glyph(kind) == glyph);
}
