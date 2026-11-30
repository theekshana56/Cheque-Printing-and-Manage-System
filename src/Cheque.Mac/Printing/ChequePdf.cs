using System.Globalization;
using Cheque.Core;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Cheque.Mac.Printing;

// Makes the PDF page that goes to the printer, placed the way the cheque goes into the printer:
//  - exactPage: the page is exactly the cheque's size (one leaf fed by hand), turned when the cheque goes in short end first;
//  - otherwise an A4 page with the cheque at the top, at the left, centre or right paper guide.
public static class ChequePdf
{
    private const double Pt = 72.0 / 25.4;
    private const double A4W = 210, A4H = 297;

    public record Page(string Path, double WidthMm, double HeightMm, bool ExactPage, string Placed);

    // How the page is set up, in words: kept with a good print so a later print can be compared with it
    public static string Describe(ChequeTemplate t, bool exactPage) => Placement(t, exactPage).Placed;

    private static (double PageW, double PageH, double Left, int Feed, string Placed) Placement(ChequeTemplate t, bool exactPage)
    {
        var feed = t.Layout.FeedRotation is 90 or 270 ? t.Layout.FeedRotation : 0;
        double w = t.WidthMm, h = t.HeightMm;
        double pageW, pageH, left;
        string placed;
        if (exactPage)
        {
            (pageW, pageH) = feed == 0 ? (w, h) : (h, w);
            left = 0;
            placed = "page exactly the cheque's size" + (feed == 0 ? "" : $", turned {feed}\u00B0");
        }
        else
        {
            (pageW, pageH) = (A4W, A4H);
            var across = feed == 0 ? w : h;                 // how wide the cheque is across the paper path
            left = t.Layout.FeedGuide switch
            {
                "Left" => 0.0,
                "Right" => pageW - across,
                _ => (pageW - across) / 2
            };
            placed = string.Format(CultureInfo.InvariantCulture,
                "A4, cheque {0:0.0} mm from the left ({1} guide, {2})", left, t.Layout.FeedGuide,
                feed == 0 ? "not turned" : $"turned {feed}\u00B0");
        }
        return (pageW, pageH, left, feed, placed);
    }

    public static Page Make(ChequeTemplate t, bool exactPage, string title, Action<IChequeCanvas> draw)
    {
        PdfFonts.Install();
        var (pageW, pageH, left, feed, placed) = Placement(t, exactPage);
        double w = t.WidthMm, h = t.HeightMm;

        var doc = new PdfDocument();
        doc.Info.Title = title;
        var page = doc.AddPage();
        page.Width = XUnit.FromMillimeter(pageW);
        page.Height = XUnit.FromMillimeter(pageH);

        using (var g = XGraphics.FromPdfPage(page))
        {
            // The same turns as the Windows version
            var m = feed switch
            {
                90 => new XMatrix(0, 1, -1, 0, (h + left) * Pt, 0),
                270 => new XMatrix(0, -1, 1, 0, left * Pt, w * Pt),
                _ => new XMatrix(1, 0, 0, 1, left * Pt, 0)
            };
            g.MultiplyTransform(m);
            draw(new PdfCanvas(g));
        }

        // A private folder, emptied of old files, so cheque PDFs do not pile up
        var dir = Path.Combine(MacPaths.DataDir, "print");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, "*.pdf"))
        {
            try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddMinutes(-10)) File.Delete(old); }
            catch { /* still printing */ }
        }
        var path = Path.Combine(dir, $"print-{DateTime.Now:yyyyMMdd-HHmmss-fff}.pdf");
        doc.Save(path);
        return new Page(path, pageW, pageH, exactPage, placed);
    }
}
