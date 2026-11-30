using System;
using System.IO;
using System.Linq;
using System.Printing;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Cheque.Core;

namespace Cheque.App;

public static class PrintHelper
{
    // Says what happened to the page setup on the last print, or null when all is well
    public static string? LastNote { get; private set; }

    // Exactly what was sent on the last print: printer, paper, orientation, scale and where the cheque was put.
    // Two prints that show the same text here left the program identical, so any difference on paper
    // comes from the printer or from how the paper was loaded.
    public static string? LastSettings { get; private set; }

    // "Excel-style page setup": the page sent to the printer is exactly the size of the cheque, at 100 %.
    // Read from the settings at every print, so the layout designer's test page and real cheques are
    // always printed the same way.
    private static bool ExcelStyleOn()
    {
        try { return new Cheque.Data.SettingsService(AppDb.Open, Session.UserName).ExcelPageSetup(); }
        catch { return false; }
    }

    private static bool IsLandscape(PrintDialog dialog)
        => dialog.PrintTicket.PageOrientation is PageOrientation.Landscape or PageOrientation.ReverseLandscape;

    private static void AddNote(string note) => LastNote = LastNote == null ? note : LastNote + " " + note;

    // Shows the Windows print dialog and prints. Returns the printer name, or null if the user cancelled.
    // With a layout, the cheque is turned to suit how it is fed into the printer (see FeedModes) and moved
    // across to where the printer's paper guide holds it.
    // realCheque: a real cheque. If its settings differ from the last cheque that printed correctly, the person is
    // asked first, because a different paper size, tray, scale or position moves the print on the leaf.
    public static string? Print(Visual visual, string description, ChequeTemplate? template = null, bool realCheque = false)
    {
        LastNote = null;
        LastSettings = null;
        var feed = template?.Layout.FeedRotation ?? 0;
        var exact = template != null && template.WidthMm > 0 && template.HeightMm > 0 && ExcelStyleOn();

        var dialog = new PrintDialog();
        if (template != null) RestoreSettings(dialog, template);      // same printer and settings as last time, like Word
        if (exact) TrySetExactPage(dialog, template!, feed);
        else TryPortrait(dialog);
        if (dialog.ShowDialog() != true) return null;
        if (template != null) RememberSettings(dialog, template);

        if (exact)
        {
            // Again, in case it was changed in the dialog. Asking the driver is slow, so only when the page is not
            // already exactly right.
            if (IsExactPage(dialog, template!, feed) || TrySetExactPage(dialog, template!, feed))
            {
                LastSettings = Describe(dialog, "page exactly the cheque's size, cheque at its corner");
                if (realCheque && !SameAsGood(template!, LastSettings)) return null;
                KeepPending(dialog, template, LastSettings);
                return PrintExact(dialog, visual, description, template!, feed);
            }

            AddNote("The printer driver did not accept a page of exactly the cheque's size, so the normal page setup was used.");
        }

        // The page must be portrait: across the page is across the printer's paper path
        TryPortrait(dialog);
        var landscape = IsLandscape(dialog);
        if (landscape)
            AddNote("The printer stayed in landscape, so the cheque will land in the wrong place. Choose Portrait in the print dialog.");

        Visual toPrint = visual;
        var placed = "cheque at the top-left corner of the page";
        if (template != null)
        {
            var pageWidth = landscape
                ? Math.Min(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight)
                : dialog.PrintableAreaWidth;
            if (!(pageWidth > 0)) pageWidth = 793.7;              // A4 as a fallback

            var w = template.WidthMm * ChequeRenderer.MmToDip;
            var h = template.HeightMm * ChequeRenderer.MmToDip;
            var across = feed == 0 ? w : h;                       // how wide the cheque is across the paper path
            var left = template.Layout.FeedGuide switch
            {
                "Left" => 0.0,
                "Right" => pageWidth - across,
                _ => (pageWidth - across) / 2
            };
            toPrint = feed == 0 ? Moved(visual, left) : Rotated(visual, feed, w, h, left);
            placed = $"cheque {left / ChequeRenderer.MmToDip:0.0} mm from the left of a {pageWidth / ChequeRenderer.MmToDip:0.0} mm wide page " +
                     $"({template.Layout.FeedGuide} guide, {(feed == 0 ? "not turned" : $"turned {feed}\u00B0")})";
        }

        LastSettings = Describe(dialog, placed);
        if (realCheque && template != null && !SameAsGood(template, LastSettings)) return null;
        KeepPending(dialog, template, LastSettings);
        dialog.PrintVisual(toPrint, description);
        return dialog.PrintQueue?.Name;
    }

    // ===== The settings of the last cheque that printed correctly =====
    // When the person answers "Yes, it printed correctly", the exact settings of that print (printer, paper,
    // orientation, scale, tray and where the cheque was put) are kept for that bank account. Every later print
    // starts from them, and a real cheque whose settings are different is not sent without asking. So one wrong
    // choice in the Windows print dialog can no longer move the next cheques without anyone noticing.

    private static (long Account, string Settings, byte[] Ticket, string Printer)? _pending;

    private static (string Settings, string Ticket, string Printer) GoodFiles(ChequeTemplate t)
    {
        var name = $"account-{t.BankAccountId}.good";
        return (Path.Combine(SettingsFolder, name + ".txt"), Path.Combine(SettingsFolder, name + ".ticket.xml"),
                Path.Combine(SettingsFolder, name + ".printer.txt"));
    }

    // What was just sent, kept until the person says whether it printed correctly
    private static void KeepPending(PrintDialog dialog, ChequeTemplate? t, string? settings)
    {
        _pending = null;
        if (t == null || settings == null || dialog.PrintQueue == null) return;
        try
        {
            using var xml = dialog.PrintTicket.GetXmlStream();
            using var copy = new MemoryStream();
            if (xml.CanSeek) xml.Position = 0;
            xml.CopyTo(copy);
            _pending = (t.BankAccountId, settings, copy.ToArray(), dialog.PrintQueue.FullName);
        }
        catch { /* only a safety check */ }
    }

    // Called after "Yes, it printed correctly": these settings become the ones to keep for this bank account
    public static void MarkGood(ChequeTemplate t)
    {
        try
        {
            if (_pending is not { } p || p.Account != t.BankAccountId) return;
            var (settings, ticket, printer) = GoodFiles(t);
            Directory.CreateDirectory(SettingsFolder);
            File.WriteAllText(settings, p.Settings);
            File.WriteAllBytes(ticket, p.Ticket);
            File.WriteAllText(printer, p.Printer);
            _pending = null;
        }
        catch { /* only a safety check */ }
    }

    // True when these settings match the last correct print (or there is none yet), or the person chose to go on
    private static bool SameAsGood(ChequeTemplate t, string now)
    {
        string good;
        try
        {
            var file = GoodFiles(t).Settings;
            if (!File.Exists(file)) return true;
            good = File.ReadAllText(file).Trim();
        }
        catch { return true; }
        if (string.Equals(good, now.Trim(), StringComparison.Ordinal)) return true;

        var text = "These print settings are not the same as the last cheque that printed correctly from this account.\n\n" +
                   "Last correct print:\n" + good + "\n\nThis print:\n" + now + "\n\n" +
                   "A different printer, paper size, tray, scale or position moves the print on the cheque leaf.\n" +
                   "Click No, then choose the same settings in the print window. Click Yes only if you changed them on purpose.\n\n" +
                   "Print anyway?";
        var owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        var answer = owner != null
            ? MessageBox.Show(owner, text, "Print settings changed", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(text, "Print settings changed", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes) return true;
        LastNote = "Not printed: the print settings were different from the last correct print.";
        return false;
    }

    // Moves the cheque across the page to the paper guide (cheques fed long edge first)
    private static Visual Moved(Visual visual, double left)
    {
        if (Math.Abs(left) < 0.01) return visual;
        var wrapper = new ContainerVisual { Transform = new TranslateTransform(left, 0) };
        wrapper.Children.Add(visual);
        return wrapper;
    }

    // 90: (x, y) -> (h - y, x)    270: (x, y) -> (y, w - x)     then moved across to the paper guide
    private static Visual Rotated(Visual visual, int feed, double w, double h, double left)
    {
        var matrix = feed == 90
            ? new Matrix(0, 1, -1, 0, h + left, 0)
            : new Matrix(0, -1, 1, 0, left, w);
        var wrapper = new ContainerVisual { Transform = new MatrixTransform(matrix) };
        wrapper.Children.Add(visual);
        return wrapper;
    }

    // Prints on a page that is exactly the cheque's size. Position 0,0 is the corner of the page.
    private static string? PrintExact(PrintDialog dialog, Visual visual, string description, ChequeTemplate t, int feed)
    {
        var w = t.WidthMm * ChequeRenderer.MmToDip;
        var h = t.HeightMm * ChequeRenderer.MmToDip;

        Visual page = visual;
        Size size = new(w, h);
        if (feed != 0)
        {
            page = Rotated(visual, feed, w, h, 0);
            size = new Size(h, w);
        }

        dialog.PrintDocument(new OnePagePaginator(page, size), description);
        return dialog.PrintQueue?.Name;
    }

    // True when the dialog's settings already hold a portrait page of the cheque's size (no driver call needed)
    private static bool IsExactPage(PrintDialog dialog, ChequeTemplate t, int feed)
    {
        try
        {
            var w = t.WidthMm * ChequeRenderer.MmToDip;
            var h = t.HeightMm * ChequeRenderer.MmToDip;
            var across = feed == 0 ? w : h;
            var along = feed == 0 ? h : w;
            var ticket = dialog.PrintTicket;
            var got = ticket.PageMediaSize;
            if (got?.Width == null || got.Height == null) return false;
            if (ticket.PageOrientation is not PageOrientation.Portrait) return false;
            return Math.Abs(got.Width.Value - across) < 4 && Math.Abs(got.Height.Value - along) < 4;
        }
        catch { return false; }
    }

    // ===== Getting the printer ready early =====
    // The first print after the program opens is the slowest: Windows has to load the printer driver and ask it
    // what paper it takes. This does that work in the background as soon as the print window opens, so it is
    // done by the time Print is clicked. Nothing is printed and nothing is changed.
    public static void WarmUp(ChequeTemplate? template)
    {
        Task.Run(() =>
        {
            try
            {
                string? name = null;
                if (template != null)
                {
                    var (printerFile, _) = SettingsFiles(template);
                    if (File.Exists(printerFile)) name = File.ReadAllText(printerFile).Trim();
                }

                using var server = new LocalPrintServer();
                using var queue = name != null ? FindQueue(name) : server.DefaultPrintQueue;
                if (queue == null) return;
                queue.GetPrintCapabilities();                          // loads the driver and its paper list
                queue.MergeAndValidatePrintTicket(queue.UserPrintTicket ?? queue.DefaultPrintTicket, new PrintTicket());
            }
            catch { /* only a head start; printing works the same without it */ }
        });
    }

    // Finds a printer by its full name. Asks for it directly first, which is much quicker than listing every
    // printer (network and WSD printers can take seconds to list); lists them only if that fails.
    private static PrintQueue? FindQueue(string fullName)
    {
        try
        {
            if (fullName.StartsWith(@"\\", StringComparison.Ordinal))
            {
                var cut = fullName.IndexOf('\\', 2);
                if (cut > 2)
                    return new PrintServer(fullName[..cut]).GetPrintQueue(fullName[(cut + 1)..]);
            }
            else return new LocalPrintServer().GetPrintQueue(fullName);
        }
        catch { /* not found that way: list them below */ }

        return new LocalPrintServer()
            .GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections })
            .Cast<PrintQueue>()
            .FirstOrDefault(q => string.Equals(q.FullName, fullName, StringComparison.OrdinalIgnoreCase));
    }

    // Asks the driver for a portrait page the size of the cheque as it goes through the printer: as wide as the
    // cheque is across the paper path, as long as it is along it. False when the driver gives anything else.
    private static bool TrySetExactPage(PrintDialog dialog, ChequeTemplate t, int feed)
    {
        try
        {
            var w = t.WidthMm * ChequeRenderer.MmToDip;
            var h = t.HeightMm * ChequeRenderer.MmToDip;
            var across = feed == 0 ? w : h;
            var along = feed == 0 ? h : w;
            var wanted = new PrintTicket
            {
                PageMediaSize = new PageMediaSize(across, along),
                PageOrientation = PageOrientation.Portrait
            };

            var ticket = wanted;
            if (dialog.PrintQueue != null)
                ticket = dialog.PrintQueue.MergeAndValidatePrintTicket(dialog.PrintTicket, wanted).ValidatedPrintTicket;
            dialog.PrintTicket = ticket;

            var got = ticket.PageMediaSize;
            if (got?.Width == null || got.Height == null) return false;
            if (ticket.PageOrientation is PageOrientation.Landscape or PageOrientation.ReverseLandscape) return false;
            return Math.Abs(got.Width.Value - across) < 4 && Math.Abs(got.Height.Value - along) < 4;   // about 1 mm
        }
        catch { return false; }
    }

    // ===== Remembering the printer and its settings for each layout on this PC =====
    // Without this, every print starts again from Windows' default settings, so a change made in the
    // print dialog for one cheque (paper size, quality, scaling...) was lost on the next one.

    private static string SettingsFolder => Path.Combine(AppPaths.DataDir, "printer-settings");

    private static (string Printer, string Ticket) SettingsFiles(ChequeTemplate t)
    {
        var name = $"account-{t.BankAccountId}";
        return (Path.Combine(SettingsFolder, name + ".printer.txt"), Path.Combine(SettingsFolder, name + ".ticket.xml"));
    }

    private static void RestoreSettings(PrintDialog dialog, ChequeTemplate t)
    {
        try
        {
            // The settings of the last cheque that printed correctly come first; otherwise those of the last print
            var good = GoodFiles(t);
            var (printerFile, ticketFile) = File.Exists(good.Printer) && File.Exists(good.Ticket)
                ? (good.Printer, good.Ticket)
                : SettingsFiles(t);
            if (!File.Exists(printerFile) || !File.Exists(ticketFile)) return;

            var name = File.ReadAllText(printerFile).Trim();
            var queue = FindQueue(name);
            if (queue == null) return;                    // that printer is gone: Windows' default is used

            var saved = new PrintTicket(new MemoryStream(File.ReadAllBytes(ticketFile)));
            dialog.PrintQueue = queue;
            dialog.PrintTicket = queue.MergeAndValidatePrintTicket(queue.UserPrintTicket ?? queue.DefaultPrintTicket, saved)
                                      .ValidatedPrintTicket;
        }
        catch { /* a damaged or old file: start from Windows' default settings */ }
    }

    private static void RememberSettings(PrintDialog dialog, ChequeTemplate t)
    {
        try
        {
            if (dialog.PrintQueue == null) return;
            var (printerFile, ticketFile) = SettingsFiles(t);
            Directory.CreateDirectory(SettingsFolder);
            File.WriteAllText(printerFile, dialog.PrintQueue.FullName);

            using var xml = dialog.PrintTicket.GetXmlStream();
            if (xml.CanSeek) xml.Position = 0;
            using var file = File.Create(ticketFile);
            xml.CopyTo(file);
        }
        catch { /* remembering is a convenience; printing goes on */ }
    }

    private static string Describe(PrintDialog d, string placed)
    {
        try
        {
            var t = d.PrintTicket;
            var media = t.PageMediaSize;
            var paper = media?.PageMediaSizeName is PageMediaSizeName n && n != PageMediaSizeName.Unknown ? n.ToString() : "custom";
            if (media?.Width is double w && media.Height is double h)
                paper += $" {w / ChequeRenderer.MmToDip:0.#} x {h / ChequeRenderer.MmToDip:0.#} mm";
            var orientation = t.PageOrientation?.ToString() ?? "orientation not set";
            var scale = t.PageScalingFactor is int s ? $"{s} %" : "100 %";
            return $"{d.PrintQueue?.Name}: paper {paper}, {orientation}, scale {scale}, {placed}";
        }
        catch { return d.PrintQueue?.Name ?? "unknown printer"; }
    }

    private static void TryPortrait(PrintDialog dialog)
    {
        try { dialog.PrintTicket.PageOrientation = PageOrientation.Portrait; }
        catch { /* some drivers refuse; the printout is then wrong, which the test page shows */ }
    }

    // One page that holds the cheque, with the page's own size (no scaling, no margins added)
    private sealed class OnePagePaginator : DocumentPaginator
    {
        private readonly Visual _visual;
        private Size _size;

        public OnePagePaginator(Visual visual, Size size) { _visual = visual; _size = size; }

        public override DocumentPage GetPage(int pageNumber)
        {
            var area = new Rect(_size);
            return new DocumentPage(_visual, _size, area, area);
        }

        public override bool IsPageCountValid => true;
        public override int PageCount => 1;
        public override Size PageSize { get => _size; set => _size = value; }
        public override IDocumentPaginatorSource? Source => null;
    }
}
