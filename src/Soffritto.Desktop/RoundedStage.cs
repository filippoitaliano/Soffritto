using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Soffritto.Desktop;

/// <summary>
/// A grid that cuts everything inside it to rounded corners: ClipToBounds and Border.CornerRadius
/// leave the children square. <see cref="SquareTop"/> leaves the two upper corners as they are, for an area
/// that reaches only the bottom of a rounded paper.
/// </summary>
public sealed class RoundedStage : Grid
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(RoundedStage), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty SquareTopProperty = DependencyProperty.Register(
        nameof(SquareTop), typeof(bool), typeof(RoundedStage), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsArrange));

    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    public bool SquareTop { get => (bool)GetValue(SquareTopProperty); set => SetValue(SquareTopProperty, value); }

    protected override Geometry GetLayoutClip(Size layoutSlotSize)
    {
        var above = SquareTop ? Radius : 0;
        var clip = new RectangleGeometry(new Rect(0, -above, RenderSize.Width, RenderSize.Height + above), Radius, Radius);
        clip.Freeze();
        return clip;
    }
}
