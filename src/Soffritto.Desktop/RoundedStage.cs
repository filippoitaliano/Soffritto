using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>
/// A grid that cuts everything inside it to rounded corners: ClipToBounds and Border.CornerRadius
/// leave the children square.
/// </summary>
public sealed class RoundedStage : Grid
{
    public double Radius { get; set; }

    protected override Geometry GetLayoutClip(Size layoutSlotSize)
    {
        var clip = new RectangleGeometry(new Rect(RenderSize), Radius, Radius);
        clip.Freeze();
        return clip;
    }
}
