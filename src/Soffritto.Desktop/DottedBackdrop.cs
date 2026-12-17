using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Soffritto.Desktop;

/// <summary>
/// Default background of the columns when the Ctrl+T scenery is off: a page of a dotted notebook, flat
/// stone-grey paper with a regular grid of small dots. <see cref="PixelBackdrop"/> is the alternative
/// in the same greys: to bring it back, swap the element in MainWindow.xaml. With a <see cref="Canvas"/>
/// the dots move and zoom together with its content.
/// </summary>
public sealed class DottedBackdrop : FrameworkElement
{
    // 20 DIP is about the 5 mm pitch of a paper dotted notebook.
    private const double Pitch = 20;
    private const double DotSize = 2;

    private static readonly (Color Paper, Color Dot) Light = (Color.FromRgb(0xE8, 0xE8, 0xE4), Color.FromRgb(0xAE, 0xAE, 0xA8));
    private static readonly (Color Paper, Color Dot) Dark = (Color.FromRgb(0x1A, 0x1A, 0x1A), Color.FromRgb(0x5A, 0x5A, 0x57));

    // Closer than this the dots become a texture: zooming out, one in two stays.
    private const double ClosestPitch = 14;

    public static readonly DependencyProperty CanvasProperty = DependencyProperty.Register(
        nameof(Canvas), typeof(ZoomCanvas), typeof(DottedBackdrop), new PropertyMetadata(null, OnCanvasChanged));

    private (int Side, int Dot, ImageSource Image)? tile;

    /// <summary>False leaves the plain paper: behind the panels' texts the dots get in the way.</summary>
    public bool HasDots { get; init; } = true;

    public ZoomCanvas? Canvas { get => (ZoomCanvas?)GetValue(CanvasProperty); set => SetValue(CanvasProperty, value); }

    public DottedBackdrop()
    {
        IsHitTestVisible = false;
        ThemeManager.Changed += Redraw;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var colors = ThemeManager.IsDark ? Dark : Light;
        drawingContext.DrawRectangle(HasDots ? CreatePage(colors) : new SolidColorBrush(colors.Paper), null, new Rect(RenderSize));
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Redraw();
    }

    private void Redraw()
    {
        tile = null;
        InvalidateVisual();
    }

    private static void OnCanvasChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var backdrop = (DottedBackdrop)d;
        if (e.OldValue is ZoomCanvas old)
        {
            old.ViewChanged -= backdrop.InvalidateVisual;
        }

        if (e.NewValue is ZoomCanvas canvas)
        {
            canvas.ViewChanged += backdrop.InvalidateVisual;
        }

        backdrop.InvalidateVisual();
    }

    private Brush CreatePage((Color Paper, Color Dot) colors)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var zoom = Canvas?.Zoom ?? 1;
        var origin = Canvas?.Origin ?? default;
        var pitch = Pitch * zoom;

        // Where a dot is, the same at every zoom: thinned out, the ones left have not moved.
        var first = origin + new Vector(pitch / 2, pitch / 2);
        while (pitch < ClosestPitch)
        {
            pitch *= 2;
        }

        var brush = new ImageBrush(Tile(colors, (int)Math.Round(pitch * scale), Math.Max(2, (int)Math.Round(DotSize * scale * Math.Max(1, zoom)))))
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.Fill,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect((first.X - (pitch / 2)) % pitch, (first.Y - (pitch / 2)) % pitch, pitch, pitch),
        };
        brush.Freeze();
        return brush;
    }

    // The tile is a whole number of screen pixels: at 125% or 150% a vector tile would land on
    // fractions of a pixel, and the dots would come out some sharp and some blurred.
    private ImageSource Tile((Color Paper, Color Dot) colors, int side, int dot)
    {
        if (tile is { } ready && ready.Side == side && ready.Dot == dot)
        {
            return ready.Image;
        }

        var start = (side - dot) / 2;
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(colors.Paper), null, new Rect(0, 0, side, side));
            context.DrawEllipse(new SolidColorBrush(colors.Dot), null, new Point(start + (dot / 2.0), start + (dot / 2.0)), dot / 2.0, dot / 2.0);
        }

        var image = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
        image.Render(drawing);
        image.Freeze();
        tile = (side, dot, image);
        return image;
    }
}
