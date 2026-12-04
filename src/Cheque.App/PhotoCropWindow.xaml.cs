using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cheque.Core;

namespace Cheque.App;

// The person moves and zooms their photo so their face sits in the round picture, then it is saved
// as the small square JPEG (the same size as before: about 20 KB). While the photo moves, the quick view shows it;
// as soon as it stops, the view is drawn again cleanly (PhotoResampler), so zooming in never shows little squares.
public partial class PhotoCropWindow : Window
{
    private const double View = 320;          // the square on screen
    private const double Circle = 300;        // the round picture inside it

    private BitmapSource _source;
    private PhotoPyramid _photo;
    private readonly DispatcherTimer _sharpTimer = new() { Interval = TimeSpan.FromMilliseconds(70) };

    // How far in it can be zoomed: never more than 3 screen pixels for one pixel of the photo (beyond that no
    // drawing can make it look sharp), and at most 6 times
    private const double MaxEnlarge = 3, MaxZoom = 6;
    private double _baseScale;                // the photo just covers the circle at zoom 1
    private double _left, _top;               // where the photo's top-left corner is on screen
    private Point? _dragFrom;
    private bool _ready;

    public byte[]? Result { get; private set; }

    // Logo: a rounded square instead of the circle. The whole logo can fit inside it (the space around it stays
    // clear), and it is saved as a 256 x 256 PNG, so a see-through background stays see-through.
    private readonly bool _logo;
    public const int LogoSize = 256;

    public PhotoCropWindow(BitmapSource source, bool logo = false)
    {
        InitializeComponent();
        _logo = logo;
        if (logo)
        {
            Title = "Position the logo";
            TitleText.Text = "Position the logo";
            SubtitleText.Text = "Drag the logo to move it. Zoom with the slider or the mouse wheel. What is inside the square is the logo.";
            Mask.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, View, View)),
                                             new RectangleGeometry(new Rect(Inset, Inset, Circle, Circle), 40, 40));
            CircleOutline.Visibility = Visibility.Collapsed;
            SquareOutline.Visibility = Visibility.Visible;
            FitButton.Content = "Fit whole logo";
            UseButton.Content = "Use this logo";
        }
        _source = source;
        _photo = PhotoHelper.ToPyramid(source);
        _sharpTimer.Tick += (_, _) => DrawSharp();
        Reset();
        _ready = true;
        Closed += (_, _) => _sharpTimer.Stop();
    }

    private double Scale => _baseScale * ZoomSlider.Value;
    private double Inset => (View - Circle) / 2;

    private void Reset()
    {
        // A photo just covers the circle; a logo just fits inside the square
        _baseScale = Circle / (_logo ? Math.Max(_source.PixelWidth, _source.PixelHeight) : Math.Min(_source.PixelWidth, _source.PixelHeight));
        Photo.Source = _source;
        _ready = false;
        ZoomSlider.Maximum = Math.Clamp(MaxEnlarge / _baseScale, 1, MaxZoom);
        ZoomSlider.IsEnabled = ZoomSlider.Maximum > 1.05;
        ZoomHint.Visibility = ZoomSlider.Maximum < 2 ? Visibility.Visible : Visibility.Collapsed;
        ZoomSlider.Value = 1;
        _ready = true;
        _left = (View - _source.PixelWidth * _baseScale) / 2;
        _top = (View - _source.PixelHeight * _baseScale) / 2;
        Place();
    }

    // The photo always covers the whole circle: it cannot be moved so far that an empty edge shows inside it
    private void Place()
    {
        var w = _source.PixelWidth * Scale;
        var h = _source.PixelHeight * Scale;
        // A logo smaller than the square stays in its middle on that side
        _left = _logo && w <= Circle ? Inset + (Circle - w) / 2 : Math.Min(Inset, Math.Max(Inset + Circle - w, _left));
        _top = _logo && h <= Circle ? Inset + (Circle - h) / 2 : Math.Min(Inset, Math.Max(Inset + Circle - h, _top));
        Photo.Width = w;
        Photo.Height = h;
        Canvas.SetLeft(Photo, _left);
        Canvas.SetTop(Photo, _top);

        // The clean view is drawn again once the photo stops moving (a logo is small: the quick view is enough)
        SharpView.Visibility = Visibility.Hidden;
        _sharpTimer.Stop();
        if (!_logo) _sharpTimer.Start();
    }

    // The whole square view, drawn from the photo's real pixels at the screen's own resolution
    private void DrawSharp()
    {
        _sharpTimer.Stop();
        if (_dragFrom != null) { _sharpTimer.Start(); return; }       // still being dragged
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var size = (int)Math.Round(View * dpi);
            var view = PhotoResampler.Render(_photo, -_left / Scale, -_top / Scale, View / Scale, size);
            SharpView.Source = PhotoHelper.ToBitmap(view, 96 * dpi);
            SharpView.Visibility = Visibility.Visible;
        }
        catch { SharpView.Visibility = Visibility.Hidden; /* the quick view is still there */ }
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

    private void Zoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        ZoomAround(_baseScale * e.OldValue, new Point(View / 2, View / 2));
    }

    private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var old = Scale;
        _ready = false;
        ZoomSlider.Value = Math.Clamp(ZoomSlider.Value * (e.Delta > 0 ? 1.1 : 1 / 1.1), ZoomSlider.Minimum, ZoomSlider.Maximum);
        _ready = true;
        ZoomAround(old, e.GetPosition(Viewport));
        e.Handled = true;
    }

    private void Viewport_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragFrom = e.GetPosition(Viewport);
        Viewport.CaptureMouse();
    }

    private void Viewport_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragFrom is not Point from) return;
        var now = e.GetPosition(Viewport);
        _left += now.X - from.X;
        _top += now.Y - from.Y;
        _dragFrom = now;
        Place();
    }

    private void Viewport_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _dragFrom = null;
        Viewport.ReleaseMouseCapture();
    }

    // The keyboard can move the photo too
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is Slider) { base.OnPreviewKeyDown(e); return; }     // the arrows zoom there
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 20 : 4;
        switch (e.Key)
        {
            case Key.Left: _left -= step; break;
            case Key.Right: _left += step; break;
            case Key.Up: _top -= step; break;
            case Key.Down: _top += step; break;
            default: base.OnPreviewKeyDown(e); return;
        }
        Place();
        e.Handled = true;
    }

    private void Fit_Click(object sender, RoutedEventArgs e) => Reset();

    private void Rotate_Click(object sender, RoutedEventArgs e)
    {
        var turned = new TransformedBitmap(_source, new RotateTransform(90));
        turned.Freeze();
        _source = turned;
        _photo = _photo.RotateRight();
        Reset();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    // What is inside the square, drawn at 256 x 256 and kept as a PNG (the space around the logo stays clear)
    private byte[] RenderLogo()
    {
        var k = LogoSize / Circle;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
            dc.DrawImage(_source, new Rect((_left - Inset) * k, (_top - Inset) * k,
                                           _source.PixelWidth * Scale * k, _source.PixelHeight * Scale * k));
        var bitmap = new RenderTargetBitmap(LogoSize, LogoSize, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new System.IO.MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private void Use_Click(object sender, RoutedEventArgs e)
    {
        if (_logo) { Result = RenderLogo(); DialogResult = true; return; }

        // The circle's square, in the photo's own pixels
        var x = (Inset - _left) / Scale;
        var y = (Inset - _top) / Scale;
        var side = Circle / Scale;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            Result = PhotoHelper.Crop(_photo, x, y, side);
            DialogResult = true;
        }
        catch (ArgumentException ex) { MessageBox.Show(this, ex.Message, "Photo", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { Mouse.OverrideCursor = null; }
    }
}
