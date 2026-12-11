using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Soffritto.Desktop;

/// <summary>
/// The status dot of the cards (style in App.xaml): the resource colour at rest, pulsing light blue
/// while it is being read. The status in words is in its tooltip.
/// </summary>
public sealed class StatusDot : Control
{
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(Brush), typeof(StatusDot), new PropertyMetadata(Brushes.Transparent));

    public static readonly DependencyProperty IsLoadingProperty = DependencyProperty.Register(
        nameof(IsLoading), typeof(bool), typeof(StatusDot), new PropertyMetadata(false, OnIsLoadingChanged));

    private static readonly DependencyPropertyKey IsPulsingKey = DependencyProperty.RegisterReadOnly(
        nameof(IsPulsing), typeof(bool), typeof(StatusDot), new PropertyMetadata(false));

    public static readonly DependencyProperty IsPulsingProperty = IsPulsingKey.DependencyProperty;

    public static readonly DependencyProperty DotSizeProperty = DependencyProperty.Register(
        nameof(DotSize), typeof(double), typeof(StatusDot), new PropertyMetadata(10.0));

    private DispatcherTimer? hold;

    // The card this dot counts as loading in: a dot that loads makes its whole card busy (CardBusy).
    private Border? countedIn;

    public StatusDot()
    {
        Loaded += (_, _) => SyncCard();
        Unloaded += (_, _) => SyncCard();
    }

    private void SyncCard()
    {
        var card = IsLoaded && IsLoading ? CardBusy.CardOf(this) : null;        if (ReferenceEquals(card, countedIn))
        {
            return;
        }

        if (countedIn is not null)
        {
            CardBusy.RemoveLoadingDot(countedIn);
        }

        countedIn = card;
        if (card is not null)
        {
            CardBusy.AddLoadingDot(card);
        }
    }

    public Brush Color { get => (Brush)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }

    public bool IsLoading { get => (bool)GetValue(IsLoadingProperty); set => SetValue(IsLoadingProperty, value); }

    /// <summary>
    /// What the template pulses on: <see cref="IsLoading"/>, held for <see cref="CardBusy.Hold"/> after it
    /// ends, like the cards' stripes, so the short reads of one action make a single pulse.
    /// </summary>
    public bool IsPulsing => (bool)GetValue(IsPulsingProperty);

    /// <summary>Diameter of the circle; the control stays as large as the mouse-sensitive area.</summary>
    public double DotSize { get => (double)GetValue(DotSizeProperty); set => SetValue(DotSizeProperty, value); }

    private static void OnIsLoadingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var dot = (StatusDot)d;
        dot.SyncCard();
        if ((bool)e.NewValue)
        {
            dot.hold?.Stop();
            dot.SetValue(IsPulsingKey, true);
            return;
        }

        if (dot.hold is null)
        {
            dot.hold = new DispatcherTimer(DispatcherPriority.Normal, dot.Dispatcher) { Interval = CardBusy.Hold };
            dot.hold.Tick += (_, _) =>
            {
                dot.hold.Stop();
                dot.SetValue(IsPulsingKey, false);
            };
        }

        dot.hold.Stop();
        dot.hold.Start();
    }
}
