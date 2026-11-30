using System.Globalization;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Cheque.Mac.Printing;

// A measuring page at the exact size of a cheque leaf, to check that the printer prints at 100 %, in the right place.
// Hold the printed page against a real cheque leaf: the frame must match the leaf's edges and the 100 mm line must
// measure exactly 100 mm with a ruler.
public static class TestPagePdf
{
    private const double PtPerMm = 72.0 / 25.4;
    private static double P(double mm) => mm * PtPerMm;

    // chequePage: the page is exactly the cheque's size. Otherwise an A4 page with the cheque at the top, centred.
    public static void Make(string path, double widthMm, double heightMm, bool chequePage)
    {
        PdfFonts.Install();
        var doc = new PdfDocument();
        doc.Info.Title = "Cheque System printer test";
        var page = doc.AddPage();
        var pageW = chequePage ? widthMm : 210.0;
        var pageH = chequePage ? heightMm : 297.0;
        page.Width = XUnit.FromMillimeter(pageW);
        page.Height = XUnit.FromMillimeter(pageH);

        using var g = XGraphics.FromPdfPage(page);
        var x0 = chequePage ? 0 : (pageW - widthMm) / 2;
        const double y0 = 0;

        var thin = new XPen(XColors.Black, 0.4);
        var frame = new XPen(XColor.FromArgb(15, 76, 129), 0.8);
        var small = new XFont("Arial", 6);
        var text = new XFont("Arial", 8);
        var bold = new XFont("Arial", 9, XFontStyleEx.Bold);

        // The cheque's edges
        g.DrawRectangle(frame, P(x0), P(y0), P(widthMm), P(heightMm));

        // A millimetre ruler along the top and down the left side
        for (var mm = 0; mm <= (int)widthMm; mm++)
        {
            var len = mm % 10 == 0 ? 4.0 : mm % 5 == 0 ? 2.5 : 1.2;
            g.DrawLine(thin, P(x0 + mm), P(y0), P(x0 + mm), P(y0 + len));
            if (mm % 10 == 0 && mm > 0 && mm < widthMm - 3)
                g.DrawString(mm.ToString(CultureInfo.InvariantCulture), small, XBrushes.Black, P(x0 + mm) - 3, P(y0 + 6.5));
        }
        for (var mm = 0; mm <= (int)heightMm; mm++)
        {
            var len = mm % 10 == 0 ? 4.0 : mm % 5 == 0 ? 2.5 : 1.2;
            g.DrawLine(thin, P(x0), P(y0 + mm), P(x0 + len), P(y0 + mm));
            if (mm % 10 == 0 && mm > 0 && mm < heightMm - 3)
                g.DrawString(mm.ToString(CultureInfo.InvariantCulture), small, XBrushes.Black, P(x0 + 5), P(y0 + mm) + 2);
        }

        // A cross at the centre
        var cx = x0 + widthMm / 2;
        var cy = y0 + heightMm / 2;
        g.DrawLine(thin, P(cx - 5), P(cy), P(cx + 5), P(cy));
        g.DrawLine(thin, P(cx), P(cy - 5), P(cx), P(cy + 5));

        // A line that must measure exactly 100 mm
        var lineX = x0 + (widthMm - 100) / 2;
        var lineY = y0 + heightMm - 18;
        g.DrawLine(new XPen(XColors.Black, 0.8), P(lineX), P(lineY), P(lineX + 100), P(lineY));
        g.DrawLine(thin, P(lineX), P(lineY - 2), P(lineX), P(lineY + 2));
        g.DrawLine(thin, P(lineX + 100), P(lineY - 2), P(lineX + 100), P(lineY + 2));
        g.DrawString("This line must measure exactly 100 mm", text, XBrushes.Black, P(lineX + 18), P(lineY + 5));

        var size = string.Format(CultureInfo.InvariantCulture, "{0:0.0} x {1:0.0} mm", widthMm, heightMm);
        g.DrawString("Cheque System printer test", bold, XBrushes.Black, P(x0 + 14), P(y0 + 18));
        g.DrawString($"Cheque size {size}. The blue frame must match the edges of a real cheque leaf.",
                     text, XBrushes.Black, P(x0 + 14), P(y0 + 24));

        doc.Save(path);
    }
}
