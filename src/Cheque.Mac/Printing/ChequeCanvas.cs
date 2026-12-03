using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Cheque.Mac.Printing;

// Something a cheque can be drawn on: the PDF that goes to the printer, or the preview on the screen.
// Positions are in millimetres from the top-left corner; font sizes in points.
public interface IChequeCanvas
{
    void Text(string text, double pt, bool bold, double xMm, double topMm, byte gray = 0, byte alpha = 255);
    void Line(double x1, double y1, double x2, double y2, double widthPt, byte gray = 0);
    void Rect(double x, double y, double w, double h, double widthPt, byte gray = 0);
    void Picture(string base64, double x, double y, double w, double h);    // PNG or JPG, as large as fits, keeping its shape
    void PushClip(double x, double y, double w, double h);
    void PushRotate(double angleDeg, double cxMm, double cyMm);     // positive turns clockwise
    void PushTranslate(double dxMm, double dyMm);
    void Pop();
}

// Text sizes, measured with the same font engine that makes the PDF, so the preview and the print
// always break lines and shrink text in the same places
public static class TextMeasure
{
    public const double PtToMm = 25.4 / 72.0;
    public const double AscentEm = 0.905;      // Arial: from the top of the line to the baseline
    public const double LineEm = 1.149;        // Arial: the height of one line

    private static readonly object Gate = new();
    private static XGraphics? _g;

    public static double LineMm(double pt) => pt * LineEm * PtToMm;

    public static double WidthMm(string text, double pt, bool bold)
    {
        if (text.Length == 0 || pt <= 0) return 0;
        lock (Gate)
        {
            if (_g == null)
            {
                PdfFonts.Install();
                var doc = new PdfDocument();
                _g = XGraphics.FromPdfPage(doc.AddPage());      // only used to measure, never saved
            }
            var font = new XFont("Arial", pt, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
            return _g.MeasureString(text, font).Width * PtToMm;
        }
    }
}

// Draws on a PDF page (PDFsharp works in points)
public sealed class PdfCanvas : IChequeCanvas
{
    private const double Pt = 72.0 / 25.4;
    private readonly XGraphics _g;
    private readonly Stack<XGraphicsState> _states = new();

    public PdfCanvas(XGraphics g) => _g = g;

    private static XColor Color(byte gray, byte alpha = 255) => XColor.FromArgb(alpha, gray, gray, gray);

    public void Text(string text, double pt, bool bold, double xMm, double topMm, byte gray = 0, byte alpha = 255)
    {
        if (text.Length == 0) return;
        var font = new XFont("Arial", pt, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
        // Drawn on its baseline, so the letters sit exactly where the Windows version puts them
        _g.DrawString(text, font, new XSolidBrush(Color(gray, alpha)), xMm * Pt,
                      (topMm + pt * TextMeasure.AscentEm * TextMeasure.PtToMm) * Pt, XStringFormats.BaseLineLeft);
    }

    public void Line(double x1, double y1, double x2, double y2, double widthPt, byte gray = 0)
        => _g.DrawLine(new XPen(Color(gray), widthPt), x1 * Pt, y1 * Pt, x2 * Pt, y2 * Pt);

    public void Rect(double x, double y, double w, double h, double widthPt, byte gray = 0)
        => _g.DrawRectangle(new XPen(Color(gray), widthPt), x * Pt, y * Pt, w * Pt, h * Pt);

    public void Picture(string base64, double x, double y, double w, double h)
    {
        try
        {
            var bytes = Convert.FromBase64String(base64);
            if (!Cheque.Core.CustomFields.IsPicture(bytes)) return;
            var image = XImage.FromStream(new MemoryStream(bytes));
            var (px, py, pw, ph) = Cheque.Core.CustomFields.Fit(x, y, w, h, image.PixelWidth, image.PixelHeight);
            _g.DrawImage(image, px * Pt, py * Pt, pw * Pt, ph * Pt);
        }
        catch (Exception) { /* a picture that cannot be read is left out */ }
    }

    public void PushClip(double x, double y, double w, double h)
    {
        _states.Push(_g.Save());
        _g.IntersectClip(new XRect(x * Pt, y * Pt, w * Pt, h * Pt));
    }

    public void PushRotate(double angleDeg, double cxMm, double cyMm)
    {
        _states.Push(_g.Save());
        _g.RotateAtTransform(angleDeg, new XPoint(cxMm * Pt, cyMm * Pt));
    }

    public void PushTranslate(double dxMm, double dyMm)
    {
        _states.Push(_g.Save());
        _g.TranslateTransform(dxMm * Pt, dyMm * Pt);
    }

    public void Pop() => _g.Restore(_states.Pop());
}
