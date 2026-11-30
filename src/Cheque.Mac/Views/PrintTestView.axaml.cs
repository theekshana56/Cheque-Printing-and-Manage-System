using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Mac.Printing;

namespace Cheque.Mac.Views;

public partial class PrintTestView : UserControl
{
    public PrintTestView()
    {
        InitializeComponent();
        var (printers, def) = MacPrinting.ListPrinters();
        PrinterBox.ItemsSource = printers;
        PrinterBox.SelectedItem = def != null && printers.Contains(def) ? def : printers.FirstOrDefault();
        if (printers.Count == 0)
            StatusText.Text = MacPrinting.Available
                ? "No printers were found. Add the printer in System Settings › Printers & Scanners."
                : "On Windows this page opens the PDF instead of printing. Printing through CUPS works on a Mac.";
    }

    private bool ReadSize(out double w, out double h)
    {
        var ok = double.TryParse(WidthBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out w)
               & double.TryParse(HeightBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out h);
        if (ok && w is >= 50 and <= 300 && h is >= 30 and <= 200) return true;
        StatusText.Text = "Type the cheque size in millimetres, for example 177.8 and 88.9.";
        return false;
    }

    private string MakePdf(double w, double h)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cheque-system-printer-test-{DateTime.Now:HHmmss}.pdf");
        TestPagePdf.Make(path, w, h, PaperBox.SelectedIndex == 0);
        return path;
    }

    private void Pdf_Click(object? sender, RoutedEventArgs e)
    {
        if (!ReadSize(out var w, out var h)) return;
        try
        {
            var pdf = MakePdf(w, h);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(pdf) { UseShellExecute = true });
            StatusText.Text = "Opened " + pdf;
        }
        catch (Exception ex) { StatusText.Text = "Could not make the PDF: " + ex.Message; }
    }

    private void Print_Click(object? sender, RoutedEventArgs e)
    {
        if (!ReadSize(out var w, out var h)) return;
        var printer = PrinterBox.SelectedItem as string;
        if (MacPrinting.Available && printer == null) { StatusText.Text = "Choose a printer."; return; }
        try
        {
            var pdf = MakePdf(w, h);
            var r = MacPrinting.Print(pdf, printer ?? "", w, h, PaperBox.SelectedIndex == 0, "Cheque System printer test");
            StatusText.Text = (r.Ok ? "Sent to the printer." : "The printer refused it.") +
                              $"\n\nCommand: {r.Command}\n{r.Output}";
        }
        catch (Exception ex) { StatusText.Text = "Could not print: " + ex.Message; }
    }
}
