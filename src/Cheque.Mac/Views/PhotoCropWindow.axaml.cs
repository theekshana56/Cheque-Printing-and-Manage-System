using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Cheque.Core;

namespace Cheque.Mac.Views;

// The person moves, zooms and turns their photo so their face sits in the round picture (the same as on Windows),
// then it is saved as the small square picture. While the photo moves, the quick view shows it; as soon as it
// stops, the view is drawn again cleanly (PhotoResampler), so zooming in never shows little squares.
public partial class PhotoCropWindow : Window
{
    private const double View = 320;          // the square on screen
    private const double Circle = 300;        // the round picture inside it

    private Bitmap _source;
    private PhotoPyramid _photo;
    private readonly PixelFormat _format;
    private readonly DispatcherTimer _sharpTimer = new() { Interval = TimeSpan.FromMilliseconds(70) };

    // How far in it can be zoomed: never more than 3 screen pixels for one pixel of the photo, and at most 6 times
    private const double MaxEnlarge = 3, MaxZoom = 6;
    private double _baseScale;                // the photo just covers the circle at zoom 1
    private double _left, _top;               // where the photo's top-left corner is on screen
    private Point? _dragFrom;
    private bool _ready;

    public byte[]? Result { get; private set; }

    public PhotoCropWindow() : this(new WriteableBitmap(new PixelSize(16, 16), new Vector(96, 96))) { }

    // Logo: a rounded square instead of the circle. The whole logo can fit inside it (the space around it stays
    // clear), and it is saved as a 256 x 256 PNG, so a see-through background stays see-through.
    private readonly bool _logo;
    public const int LogoSize = 256;

    public PhotoCropWindow(Bitmap source, bool logo = false)
    {
        InitializeComponent();
        _logo = logo;
        if (logo)
        {
            Title = "Position the logo";
            TitleText.Text = "Position the logo";
            SubtitleText.Text = "Drag the logo to move it. Zoom with the slider or by scrolling. What is inside the square is the logo.";
            Mask.Data = new Avalonia.Media.CombinedGeometry(Avalonia.Media.GeometryCombineMode.Exclude,
                new Avalonia.Media.RectangleGeometry(new Rect(0, 0, View, View)),
                new Avalonia.Media.RectangleGeometry(new Rect(Inset, Inset, Circle, Circle)) { RadiusX = 40, RadiusY = 40 });
            CircleOutline.IsVisible = false;
            SquareOutline.IsVisible = true;
            FitButton.Content = "Fit whole logo";
            UseButton.Content = "Use this logo";
        }
        _source = source;
        (_photo, _format) = Avatar.ToPyramid(source);
        _sharpTimer.Tick += (_, _) => DrawSharp();
        Reset();

        ZoomSlider.PropertyChanged += (_, e) =>
        {
            if (_ready && e.Property == RangeBase.ValueProperty && e.OldValue is double old)
                ZoomAround(_baseScale * old, new Point(View / 2, View / 2));
        };
        Viewport.PointerPressed += (_, e) =>
        {
            _dragFrom = e.GetPosition(Viewport);
            e.Pointer.Capture(Viewport);
        };
        Viewport.PointerMoved += (_, e) =>
        {
            if (_dragFrom is not Point from) return;
            var now = e.GetPosition(Viewport);
            _left += now.X - from.X;
            _top += now.Y - from.Y;
            _dragFrom = now;
            Place();
        };
        Viewport.PointerReleased += (_, e) =>
        {
            _dragFrom = null;
            e.Pointer.Capture(null);
        };
        Viewport.PointerWheelChanged += (_, e) =>
        {
            var old = Scale;
            _ready = false;
            ZoomSlider.Value = Math.Clamp(ZoomSlider.Value * (e.Delta.Y > 0 ? 1.1 : 1 / 1.1), ZoomSlider.Minimum, ZoomSlider.Maximum);
            _ready = true;
            ZoomAround(old, e.GetPosition(Viewport));
            e.Handled = true;
        };
        _ready = true;
    }

    private double Scale => _baseScale * ZoomSlider.Value;
    private static double Inset => (View - Circle) / 2;

    private void Reset()
    {
        var w = _source.PixelSize.Width;
        var h = _source.PixelSize.Height;
        // A photo just covers the circle; a logo just fits inside the square
        _baseScale = Circle / (_logo ? Math.Max(w, h) : Math.Min(w, h));
        Photo.Source = _source;
        var wasReady = _ready;
        _ready = false;
        ZoomSlider.Maximum = Math.Clamp(MaxEnlarge / _baseScale, 1, MaxZoom);
        ZoomSlider.IsEnabled = ZoomSlider.Maximum > 1.05;
        ZoomHint.IsVisible = ZoomSlider.Maximum < 2;
        ZoomSlider.Value = 1;
        _ready = wasReady;
        _left = (View - w * _baseScale) / 2;
        _top = (View - h * _baseScale) / 2;
        Place();
    }

    // The photo always covers the whole circle: it cannot be moved so far that an empty edge shows inside it
    private void Place()
    {
        var w = _source.PixelSize.Width * Scale;
        var h = _source.PixelSize.Height * Scale;
        // A logo smaller than the square stays in its middle on that side
        _left = _logo && w <= Circle ? Inset + (Circle - w) / 2 : Math.Min(Inset, Math.Max(Inset + Circle - w, _left));
        _top = _logo && h <= Circle ? Inset + (Circle - h) / 2 : Math.Min(Inset, Math.Max(Inset + Circle - h, _top));
        Photo.Width = w;
        Photo.Height = h;
        Canvas.SetLeft(Photo, _left);
        Canvas.SetTop(Photo, _top);

        // The clean view is drawn again once the photo stops moving
        SharpView.IsVisible = false;
        _sharpTimer.Stop();
        if (!_logo) _sharpTimer.Start();       // a logo is small: the quick view is enough
    }

    // The whole square view, drawn from the photo's real pixels at the screen's own resolution (Retina too)
    private void DrawSharp()
    {
        _sharpTimer.Stop();
        if (_dragFrom != null) { _sharpTimer.Start(); return; }       // still being dragged
        try
        {
            var dpi = RenderScaling;
            var size = (int)Math.Round(View * dpi);
            var view = PhotoResampler.Render(_photo, -_left / Scale, -_top / Scale, View / Scale, size);
            var old = SharpView.Source as IDisposable;
            SharpView.Source = Avatar.ToBitmap(view, _format, 96 * dpi);
            old?.Dispose();
            SharpView.IsVisible = true;
        }
        catch { SharpView.IsVisible = false; /* the quick view is still there */ }
    }

    // Zooms keeping the given point (on screen) over the same spot of the photo
    private void ZoomAround(double oldScale, Point at)
    {
        var px = (at.X - _left) / oldScale;
        var py = (at.Y - _top) / oldScale;
        _left = at.X - px * Scale;
        _top = at.Y - py * Scale;
        Place();
    }

    // The arrow keys move the photo too (Shift: further)
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (FocusManager?.GetFocusedElement() is Slider) { base.OnKeyDown(e); return; }    // the arrows zoom there
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 20 : 4;
        switch (e.Key)
        {
            case Key.Left: _left -= step; break;
            case Key.Right: _left += step; break;
            case Key.Up: _top -= step; break;
            case Key.Down: _top += step; break;
            default: base.OnKeyDown(e); return;
        }
        Place();
        e.Handled = true;
    }

    private void Fit_Click(object? sender, RoutedEventArgs e) => Reset();

    private void Rotate_Click(object? sender, RoutedEventArgs e)
    {
        _photo = _photo.RotateRight();
        var turned = Avatar.ToBitmap(_photo.Full, _format);
        _source.Dispose();
        _source = turned;
        Reset();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    // What is inside the square, drawn at 256 x 256 and kept as a PNG (the space around the logo stays clear)
    private byte[] RenderLogo()
    {
        var k = LogoSize / Circle;
        using var bitmap = new RenderTargetBitmap(new PixelSize(LogoSize, LogoSize), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            var size = _source.PixelSize;
            ctx.DrawImage(_source, new Rect(0, 0, size.Width, size.Height),
                          new Rect((_left - Inset) * k, (_top - Inset) * k, size.Width * Scale * k, size.Height * Scale * k));
        }
        using var ms = new MemoryStream();
        bitmap.Save(ms);
        return ms.ToArray();
    }

    private async void Use_Click(object? sender, RoutedEventArgs e)
    {
        if (_logo) { Result = RenderLogo(); Close(); return; }

        // The circle's square, in the photo's own pixels
        var x = (Inset - _left) / Scale;
        var y = (Inset - _top) / Scale;
        var side = Circle / Scale;
        try
        {
            Result = Avatar.Crop(_photo, _format, x, y, side);
            Close();
        }
        catch (ArgumentException ex) { await Dialogs.Warn(this, ex.Message, "Photo"); }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _sharpTimer.Stop();
        _source.Dispose();
        (SharpView.Source as IDisposable)?.Dispose();
    }
}
