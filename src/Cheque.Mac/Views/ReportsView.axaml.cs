using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Cheque.Core;
using Cheque.Data;
using Cheque.Mac.Reports;

namespace Cheque.Mac.Views;

// The Admin's reports (the same PDFs and tables as Windows)
public partial class ReportsView : UserControl
{
    private static readonly FilePickerFileType PdfType = new("PDF file") { Patterns = new[] { "*.pdf" } };

    private List<ChequeFact> _facts = new();
    private List<Flag> _flags = new();
    private string _company = "";

    public ReportsView()
    {
        InitializeComponent();
        AttachedToVisualTree += async (_, _) => await Reload();
    }

    private Window Owner => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("No window.");

    private string CompanyText => string.IsNullOrWhiteSpace(_company) ? "(company name not set: see Settings)" : _company;

    private async Task Reload()
    {
        try
        {
            var (facts, flags, company) = await Task.Run(() =>
            {
                var s = Db.Settings();
                var all = new ReportService(Db.Open).LoadFacts();
                return (all, ReportRules.Find(all, s.LoadFlagOptions()), s.CompanyName());
            });
            _facts = facts;
            _flags = flags;
            _company = company;
            RegisterGrid.ItemsSource = _facts;
            FlagsGrid.ItemsSource = _flags;
            var gaps = _flags.Where(f => f.Code == ReportRules.Gap).Select(f => f.Detail).ToList();
            GapText.Text = gaps.Count == 0 ? "No gaps in cheque numbers." : "⚠ " + string.Join("  ", gaps);
            DayPicker.SelectedDate ??= DateTime.Today;
            ShowDaily();
        }
        catch (Exception ex) { GapText.Text = "Could not load the reports: " + ex.Message; }
    }

    private void Tab_Changed(object? sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { IsChecked: true } || RegisterPanel == null) return;
        RegisterPanel.IsVisible = TabRegister.IsChecked == true;
        DailyPanel.IsVisible = TabDaily.IsChecked == true;
        FlagsPanel.IsVisible = TabFlags.IsChecked == true;
        LogPanel.IsVisible = TabLog.IsChecked == true;
    }

    // ===== Daily =====

    private DailyReport CurrentDaily() => DailyReport.Build(_facts, DayPicker.SelectedDate ?? DateTime.Today, _flags);

    private void Day_Changed(object? sender, SelectionChangedEventArgs e) => ShowDaily();

    private void ShowDaily()
    {
        if (DayPicker?.SelectedDate == null) return;
        var d = CurrentDaily();
        DailyPrintedGrid.ItemsSource = d.Printed;
        DailyVoidedGrid.ItemsSource = d.Voided;
        DailyFlagsGrid.ItemsSource = d.Flags;
        DailySummary.Text = $"{d.Printed.Count} printed ({Money.Currency} {Money.Format(d.PrintedCents)}), " +
                            $"{d.Voided.Count} voided, {d.DraftsCreated} new drafts, {d.Flags.Count} flagged.";
    }

    // ===== PDFs =====

    private async Task<string?> AskPdf(string fileName) => await Files.PickSave(Owner, "Save the report", fileName, "pdf", PdfType);

    private static void Finish(string path, string what)
    {
        try { Db.Audit("REPORT_EXPORTED", what); } catch { /* the file is saved */ }
        Files.OpenWithDefaultApp(path);
    }

    private async Task MakePdf(string fileName, string what, Action<string> make)
    {
        var path = await AskPdf(fileName);
        if (path == null) return;
        try
        {
            await Task.Run(() => make(path));
            Finish(path, what);
        }
        catch (Exception ex) { await Dialogs.Warn(Owner, "Could not create the PDF: " + ex.Message); }
    }

    private async void ExportRegister_Click(object? sender, RoutedEventArgs e)
        => await MakePdf($"Cheque-register-{DateTime.Today:yyyy-MM-dd}.pdf", "Cheque register",
                         p => ReportPdf.Register(p, CompanyText, Session.UserName, _facts, _flags));

    private async void ExportDaily_Click(object? sender, RoutedEventArgs e)
    {
        var d = CurrentDaily();
        await MakePdf($"Daily-report-{d.Date:yyyy-MM-dd}.pdf", $"Daily report for {d.Date:yyyy-MM-dd}",
                      p => ReportPdf.Daily(p, CompanyText, Session.UserName, d));
    }

    private async void ExportFlags_Click(object? sender, RoutedEventArgs e)
        => await MakePdf($"Unusual-activity-{DateTime.Today:yyyy-MM-dd}.pdf", "Unusual activity report",
                         p => ReportPdf.Flags(p, CompanyText, Session.UserName, _flags));

    private DateTime? LogSince() => PeriodBox.SelectedIndex switch
    {
        0 => DateTime.Today.ToUniversalTime(),
        1 => DateTime.Today.AddDays(-6).ToUniversalTime(),
        2 => DateTime.Today.AddDays(-29).ToUniversalTime(),
        _ => null
    };

    private string PeriodText => (PeriodBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";

    private async void ExportLog_Click(object? sender, RoutedEventArgs e)
    {
        var since = LogSince();
        var risky = RiskyOnlyBox.IsChecked == true;
        var period = PeriodText;
        var path = await AskPdf($"Activity-log-{DateTime.Today:yyyy-MM-dd}.pdf");
        if (path == null) return;
        try
        {
            LogMessage.Text = "Creating the PDF…";
            var count = await Task.Run(() =>
            {
                var log = Db.ActivityLog();
                var entries = log.Query(since, risky, null, 100000);
                var check = log.Verify();
                ReportPdf.ActivityLog(path, CompanyText, Session.UserName, period, risky, entries, check.Ok, check.BrokenAtId);
                return entries.Count;
            });
            Finish(path, $"Activity log ({period}{(risky ? ", risky only" : "")}, {count} entries)");
            LogMessage.Text = $"Saved {count} entries.";
        }
        catch (Exception ex)
        {
            LogMessage.Text = "";
            await Dialogs.Warn(Owner, "Could not create the PDF: " + ex.Message);
        }
    }

    // ===== Tables =====

    private async void ExportRegisterTable_Click(object? sender, RoutedEventArgs e)
        => await Files.Export(Owner, "Cheque-register", "Cheque register (table)", () => ExportTables.Register(_facts));

    private async void ExportFlagsTable_Click(object? sender, RoutedEventArgs e)
        => await Files.Export(Owner, "Unusual-activity", "Unusual activity (table)", () => ExportTables.Flags(_flags));

    private async void ExportLogTable_Click(object? sender, RoutedEventArgs e)
    {
        var since = LogSince();
        var risky = RiskyOnlyBox.IsChecked == true;
        await Files.Export(Owner, "Activity-log", "Activity log (table)",
                           () => ExportTables.Log(Db.ActivityLog().Query(since, risky, null, 100000)));
    }

    // ===== Seal check =====

    private async void CheckSeal_Click(object? sender, RoutedEventArgs e)
    {
        if (!long.TryParse((SealEntriesBox.Text ?? "").Replace(",", "").Trim(), out var entries) || entries < 1)
        {
            SealResult.Foreground = Brush.Parse("#B42318");
            SealResult.Text = "Type the number of entries printed on the PDF.";
            return;
        }
        var code = SealCodeBox.Text ?? "";
        var match = await Task.Run(() => new LogSealService(Db.Open).Matches(entries, code));
        SealResult.Foreground = Brush.Parse(match ? "#067647" : "#B42318");
        SealResult.Text = match
            ? "✓ Match. The log still contains exactly the history shown on that PDF."
            : "✗ No match. Either the code was typed wrongly, or the log is different from the one on that PDF. " +
              "Check the code first. If it is right, ask who restored a backup or changed the data.";
    }
}
