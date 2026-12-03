using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Cheque.Core;
using Cheque.Mac.Printing;

namespace Cheque.Mac.Views;

// The cheque on the screen, drawn by the same code as the printed PDF. It shows the cheque itself, so the
// printer shift is left out (the shift only corrects where the printer puts things, not where they belong).
public class ChequePreviewControl : Control
{
    private ChequeTemplate? _template;
    private ChequeRow? _cheque;
    private PrintOptions? _options;

    public bool ShowPaper { get; set; } = true;
    public string? Stamp { get; set; }               // "PRINTED" or "VOID" across the cheque
    public Color StampColor { get; set; } = Colors.Gray;

    public void Show(ChequeTemplate template, ChequeRow cheque, PrintOptions? options)
    {
        _template = template;
        _cheque = cheque;
        _options = options;
        InvalidateMeasure();
        InvalidateVisual();
    }

    // Keeps the cheque's shape: as wide as the space allows
    protected override Size MeasureOverride(Size available)
    {
        if (_template == null) return new Size(0, 0);
        var w = double.IsInfinity(available.Width) ? _template.WidthMm * 4 : available.Width;
        var h = w * _template.HeightMm / _template.WidthMm;
        if (!double.IsInfinity(available.Height) && h > available.Height)
        {
            h = available.Height;
            w = h * _template.WidthMm / _template.HeightMm;
        }
        return new Size(w, h);
    }

    public override void Render(DrawingContext context)
    {
        if (_template == null || _cheque == null) return;
        var scale = Bounds.Width / _template.WidthMm;
        if (!(scale > 0)) return;

        var t = new ChequeTemplate
        {
            Id = _template.Id, BankAccountId = _template.BankAccountId, WidthMm = _template.WidthMm,
            HeightMm = _template.HeightMm, OffsetXMm = 0, OffsetYMm = 0, Layout = _template.Layout
        };
        var area = new Rect(0, 0, t.WidthMm * scale, t.HeightMm * scale);
        using (context.PushClip(area))
        {
            if (ShowPaper) context.DrawRectangle(Brushes.White, new Pen(new SolidColorBrush(Color.Parse("#D0D5DD")), 1), area);
            var canvas = new ScreenCanvas(context, scale);
            ChequeArt.DrawFields(canvas, t, _cheque, _options);
            canvas.Done();

            if (Stamp != null)
            {
                var text = new FormattedText(Stamp, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Arial", FontStyle.Normal, FontWeight.Bold), area.Height / 4,
                    new SolidColorBrush(StampColor, 0.35));
                var centre = area.Center;
                var m = Matrix.CreateTranslation(-centre.X, -centre.Y) * Matrix.CreateRotation(-12 * Math.PI / 180) *
                        Matrix.CreateTranslation(centre.X, centre.Y);
                using (context.PushTransform(m))
                    context.DrawText(text, new Point(centre.X - text.Width / 2, centre.Y - text.Height / 2));
            }
        }
    }
}

// Draws on the screen at "scale" pixels per millimetre
public sealed class ScreenCanvas : IChequeCanvas
{
    private const double PtToMm = TextMeasure.PtToMm;
    private readonly DrawingContext _dc;
    private readonly double _s;
    private readonly Stack<DrawingContext.PushedState> _states = new();

    public ScreenCanvas(DrawingContext dc, double pixelsPerMm)
    {
        _dc = dc;
        _s = pixelsPerMm;
    }

    private static IBrush Brush(byte gray, byte alpha = 255) => new SolidColorBrush(Color.FromArgb(alpha, gray, gray, gray));

    public void Text(string text, double pt, bool bold, double xMm, double topMm, byte gray = 0, byte alpha = 255)
    {
        if (text.Length == 0 || pt <= 0) return;
        var size = pt * PtToMm * _s;
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Arial", FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal), size, Brush(gray, alpha));
        // Placed by its baseline, like the PDF
        var top = (topMm + pt * TextMeasure.AscentEm * PtToMm) * _s - ft.Baseline;
        _dc.DrawText(ft, new Point(xMm * _s, top));
    }

    public void Line(double x1, double y1, double x2, double y2, double widthPt, byte gray = 0)
        => _dc.DrawLine(new Pen(Brush(gray), Math.Max(0.6, widthPt * PtToMm * _s)), new Point(x1 * _s, y1 * _s), new Point(x2 * _s, y2 * _s));

    public void Rect(double x, double y, double w, double h, double widthPt, byte gray = 0)
        => _dc.DrawRectangle(null, new Pen(Brush(gray), Math.Max(0.6, widthPt * PtToMm * _s)), new Rect(x * _s, y * _s, w * _s, h * _s));

    // A picture is read once and kept, so the preview redraws quickly
    private static readonly Dictionary<string, Avalonia.Media.Imaging.Bitmap?> Pictures = new();

    public void Picture(string base64, double x, double y, double w, double h)
    {
        Avalonia.Media.Imaging.Bitmap? bitmap;
        lock (Pictures)
        {
            if (!Pictures.TryGetValue(base64, out bitmap))
            {
                try
                {
                    var bytes = Convert.FromBase64String(base64);
                    bitmap = CustomFields.IsPicture(bytes) ? new Avalonia.Media.Imaging.Bitmap(new MemoryStream(bytes)) : null;
                }
                catch (Exception) { bitmap = null; }
                if (Pictures.Count > 30) Pictures.Clear();
                Pictures[base64] = bitmap;
            }
        }
        if (bitmap == null) return;
        var (px, py, pw, ph) = CustomFields.Fit(x, y, w, h, bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        _dc.DrawImage(bitmap, new Rect(px * _s, py * _s, pw * _s, ph * _s));
    }

    public void PushClip(double x, double y, double w, double h)
        => _states.Push(_dc.PushClip(new Rect(x * _s, y * _s, w * _s, h * _s)));

    public void PushRotate(double angleDeg, double cxMm, double cyMm)
    {
        double cx = cxMm * _s, cy = cyMm * _s;
        var m = Matrix.CreateTranslation(-cx, -cy) * Matrix.CreateRotation(angleDeg * Math.PI / 180) * Matrix.CreateTranslation(cx, cy);
        _states.Push(_dc.PushTransform(m));
    }

    public void PushTranslate(double dxMm, double dyMm)
        => _states.Push(_dc.PushTransform(Matrix.CreateTranslation(dxMm * _s, dyMm * _s)));

    public void Pop() => _states.Pop().Dispose();

    // Anything left open is closed (the drawing code always pops, this is a safety net)
    public void Done()
    {
        while (_states.Count > 0) _states.Pop().Dispose();
    }
}
