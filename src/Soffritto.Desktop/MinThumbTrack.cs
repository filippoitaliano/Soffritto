using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Soffritto.Desktop;

/// <summary>
/// The Track of the ScrollBar style in App.xaml, honouring the thumb's MinHeight/MinWidth. WPF's Track ignores
/// them: its minimum is half a system arrow button (about 8 px), so on long lists it gave the thumb a slot
/// smaller than its MinHeight and the capsule came out clipped. Here the slot is never shorter than the
/// minimum: the thumb's travel shrinks instead, and the drag maps onto the shorter travel.
/// </summary>
public class MinThumbTrack : Track
{
    private double density = double.NaN;
    private double thumbCenter = double.NaN;

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        // The base decides visibility (nothing to scroll → hidden) and handles the Slider case.
        var result = base.ArrangeOverride(arrangeSize);
        density = double.NaN;
        thumbCenter = double.NaN;
        if (Visibility != Visibility.Visible || double.IsNaN(ViewportSize) || Thumb is null)
        {
            return result;
        }

        var vertical = Orientation == Orientation.Vertical;
        var trackLength = vertical ? arrangeSize.Height : arrangeSize.Width;
        var range = Math.Max(0.0, Maximum - Minimum);
        var viewport = Math.Max(0.0, ViewportSize);
        var minThumb = vertical ? Thumb.MinHeight : Thumb.MinWidth;
        var thumbLength = Math.Max(Math.Min(minThumb, trackLength), trackLength * viewport / (range + viewport));
        var travel = trackLength - thumbLength;
        if (range <= 0 || travel <= 0)
        {
            return result;
        }

        var offset = Math.Clamp(Value - Minimum, 0, range);
        // At Value == Maximum, travel * range / range can round above travel: a negative slot makes Rect throw.
        var decrease = Math.Min(travel, travel * offset / range);
        var increase = Math.Max(0.0, travel - decrease);
        density = range / travel;

        // Same placement as Track: reversed (vertical bars) puts the decrease button first.
        var reversed = IsDirectionReversed;
        if (vertical)
        {
            var thumbStart = reversed ? decrease : increase;
            Place(DecreaseRepeatButton, new Rect(0, reversed ? 0 : increase + thumbLength, arrangeSize.Width, decrease));
            Place(IncreaseRepeatButton, new Rect(0, reversed ? decrease + thumbLength : 0, arrangeSize.Width, increase));
            Thumb.Arrange(new Rect(0, thumbStart, arrangeSize.Width, thumbLength));
            thumbCenter = thumbStart + thumbLength / 2;
        }
        else
        {
            var thumbStart = reversed ? increase : decrease;
            Place(DecreaseRepeatButton, new Rect(reversed ? increase + thumbLength : 0, 0, decrease, arrangeSize.Height));
            Place(IncreaseRepeatButton, new Rect(reversed ? 0 : decrease + thumbLength, 0, increase, arrangeSize.Height));
            Thumb.Arrange(new Rect(thumbStart, 0, thumbLength, arrangeSize.Height));
            thumbCenter = thumbStart + thumbLength / 2;
        }

        return result;
    }

    public override double ValueFromDistance(double horizontal, double vertical)
    {
        if (double.IsNaN(density))
        {
            return base.ValueFromDistance(horizontal, vertical);
        }

        var sign = IsDirectionReversed ? -1 : 1;
        return Orientation == Orientation.Horizontal ? sign * horizontal * density : -sign * vertical * density;
    }

    public override double ValueFromPoint(Point pt)
    {
        if (double.IsNaN(density))
        {
            return base.ValueFromPoint(pt);
        }

        var sign = IsDirectionReversed ? -1 : 1;
        var value = Orientation == Orientation.Horizontal
            ? Value + sign * (pt.X - thumbCenter) * density
            : Value - sign * (pt.Y - thumbCenter) * density;
        return Math.Clamp(value, Minimum, Maximum);
    }

    private static void Place(UIElement? element, Rect rect) => element?.Arrange(rect);
}
