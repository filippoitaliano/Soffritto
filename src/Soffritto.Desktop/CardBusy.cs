using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Soffritto.Desktop;

// Busy card: the background turns into 45-degree stripes, slanted to the right, in two close
// shades that scroll, like the buttons of garden.filippoitaliano.com/atmosfere while a track is
// playing (20 px stripes), on the card cream and softer. The brush is the card's own while it is busy:
// the Section style's brush is frozen and cannot be animated. When it turns off, the style comes back.
//
// The stripes fade in from the card's colour and fade back out to it. An action is often a chain of
// short reads: the card stays busy for Hold after the last one ends, so a new read in the meantime
// continues the same stripes instead of switching them off and on again.
public static class CardBusy
{
    public static readonly DependencyProperty IsBusyProperty = DependencyProperty.RegisterAttached(
        "IsBusy",
        typeof(bool),
        typeof(CardBusy),
        new PropertyMetadata(false, OnIsBusyChanged));

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State",
        typeof(BusyState),
        typeof(CardBusy),
        new PropertyMetadata(null));

    // The gradient runs diagonally: a 40 px period along the diagonal gives 20 px stripes, and
    // horizontally the pattern repeats every 40·√2 px, which is the scroll of one cycle.
    private const double Period = 40;
    private static readonly double Step = Period / Math.Sqrt(2);
    private static readonly double Loop = Period * Math.Sqrt(2);

    private static readonly TimeSpan LoopDuration = TimeSpan.FromSeconds(1.8);
    private static readonly TimeSpan FadeIn = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan FadeOut = TimeSpan.FromMilliseconds(700);

    /// <summary>How long the stripes stay after the work ends, waiting for the next step of the same action.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(500);

    // How many status dots inside the card are loading: any one of them makes the whole card busy.
    private static readonly DependencyProperty LoadingDotsProperty = DependencyProperty.RegisterAttached(
        "LoadingDots",
        typeof(int),
        typeof(CardBusy),
        new PropertyMetadata(0));

    /// <summary>
    /// Prefix of the two theme colours of the stripes, <c>{Palette}Light</c> and <c>{Palette}Warm</c>.
    /// The default is the cards' cream; a layer over another background names its own tones.
    /// </summary>
    public static readonly DependencyProperty PaletteProperty = DependencyProperty.RegisterAttached(
        "Palette",
        typeof(string),
        typeof(CardBusy),
        new PropertyMetadata("Theme.Busy"));

    public static string GetPalette(DependencyObject element) => (string)element.GetValue(PaletteProperty);

    public static void SetPalette(DependencyObject element, string value) => element.SetValue(PaletteProperty, value);

    public static bool GetIsBusy(DependencyObject element) => (bool)element.GetValue(IsBusyProperty);

    public static void SetIsBusy(DependencyObject element, bool value) => element.SetValue(IsBusyProperty, value);

    /// <summary>
    /// The card an element sits in: the nearest ancestor Border that uses <see cref="IsBusyProperty"/>
    /// (bound or set). Null outside a card.
    /// </summary>
    public static Border? CardOf(DependencyObject element)
    {
        for (var current = VisualTreeHelper.GetParent(element); current is not null; current = VisualTreeHelper.GetParent(current))
        {
            // Set in a DataTemplate the value is not local (its source is ParentTemplate): ask for any non-default source.
            if (current is Border border && DependencyPropertyHelper.GetValueSource(border, IsBusyProperty).BaseValueSource != BaseValueSource.Default)
            {
                return border;
            }
        }

        return null;
    }

    /// <summary>A status dot inside the card started loading (see <see cref="StatusDot"/>).</summary>
    public static void AddLoadingDot(Border card)
    {
        card.SetValue(LoadingDotsProperty, (int)card.GetValue(LoadingDotsProperty) + 1);        Update(card);
    }

    /// <summary>A status dot inside the card stopped loading, or left the card while loading.</summary>
    public static void RemoveLoadingDot(Border card)
    {
        card.SetValue(LoadingDotsProperty, Math.Max(0, (int)card.GetValue(LoadingDotsProperty) - 1));
        Update(card);
    }

    private static bool IsEffectivelyBusy(Border card) => GetIsBusy(card) || (int)card.GetValue(LoadingDotsProperty) > 0;

    private static void OnIsBusyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Border border)
        {
            Update(border);
        }
    }

    private static void Update(Border border)
    {
        var state = (BusyState?)border.GetValue(StateProperty);
        if (IsEffectivelyBusy(border))
        {
            if (state is null)
            {
                state = new BusyState(border);
                border.SetValue(StateProperty, state);
            }

            state.Show();
        }
        else
        {
            state?.HideLater();
        }
    }

    private sealed class BusyState
    {
        private readonly Border border;
        private readonly DispatcherTimer hold;
        private LinearGradientBrush? brush;
        private Color baseColor;
        private int fadeOut;

        public BusyState(Border border)
        {
            this.border = border;
            hold = new DispatcherTimer(DispatcherPriority.Normal, border.Dispatcher) { Interval = Hold };
            hold.Tick += (_, _) =>
            {
                hold.Stop();
                FadeToBase();
            };
        }

        public void Show()
        {
            hold.Stop();
            fadeOut++;

            // The shades come from the theme (Theme.BusyLight/BusyWarm, or the border's Palette), day or night.
            var palette = GetPalette(border);
            var light = border.TryFindResource(palette + "Light") as Color? ?? Colors.White;
            var warm = border.TryFindResource(palette + "Warm") as Color? ?? Colors.White;

            if (brush is null)
            {
                baseColor = (border.Background as SolidColorBrush)?.Color ?? light;
                brush = Stripes(baseColor);
                border.Background = brush;
            }

            Animate(brush, light, warm, FadeIn, completed: null);
        }

        public void HideLater()
        {
            if (brush is not null)
            {
                hold.Stop();
                hold.Start();
            }
        }

        private void FadeToBase()
        {
            if (brush is null)
            {
                return;
            }

            var generation = ++fadeOut;
            Animate(brush, baseColor, baseColor, FadeOut, () =>
            {
                // A Show in the meantime bumped the generation: the stripes stay.
                if (generation == fadeOut && !IsEffectivelyBusy(border))
                {
                    border.ClearValue(Border.BackgroundProperty);
                    brush = null;
                }
            });
        }

        private static void Animate(LinearGradientBrush target, Color light, Color warm, TimeSpan duration, Action? completed)
        {
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
            for (var i = 0; i < target.GradientStops.Count; i++)
            {
                var animation = new ColorAnimation(i < 2 ? light : warm, duration) { EasingFunction = ease };
                if (i == 0 && completed is not null)
                {
                    animation.Completed += (_, _) => completed();
                }

                target.GradientStops[i].BeginAnimation(GradientStop.ColorProperty, animation, HandoffBehavior.SnapshotAndReplace);
            }
        }

        // Every stop starts from the card's colour: the stripes rise out of it.
        private static LinearGradientBrush Stripes(Color start)
        {
            var shift = new TranslateTransform();
            var stripes = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(0, 0),
                EndPoint = new Point(Step, Step),
                SpreadMethod = GradientSpreadMethod.Repeat,
                Transform = shift,
            };
            stripes.GradientStops.Add(new GradientStop(start, 0));
            stripes.GradientStops.Add(new GradientStop(start, 0.5));
            stripes.GradientStops.Add(new GradientStop(start, 0.5));
            stripes.GradientStops.Add(new GradientStop(start, 1));
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, Loop, LoopDuration) { RepeatBehavior = RepeatBehavior.Forever });
            return stripes;
        }
    }
}
