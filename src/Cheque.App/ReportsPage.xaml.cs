using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;
using Cheque.Data;
using Microsoft.Win32;
using System.Windows.Media;

namespace Cheque.App;

public partial class ReportsPage : UserControl
{
    private List<ChequeFact> _facts = new();
    private List<Flag> _flags = new();
    private string _company = "";

    public ReportsPage() { InitializeComponent(); }

    private string CompanyText => string.IsNullOrWhiteSpace(_company)
        ? "(company name not set: see Settings)" : _company;

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        SelectTab("register");
        await Reload();
    }

    private async Task Reload()
    {
        try
        {
            var (facts, flags, company) = await Task.Run(() =>
            {
                var s = new SettingsService(AppDb.Open, Session.UserName);
                var all = new ReportService(AppDb.Open).LoadFacts();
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
        catch (Exception ex)
        {
            MessageBox.Show("Could not load the reports: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------- tabs ----------

    private void Tab_Click(object sender, RoutedEventArgs e) => SelectTab((string)((Button)sender).Tag);

    private void SelectTab(string tab)
    {
        RegisterPanel.Visibility = tab == "register" ? Visibility.Visible : Visibility.Collapsed;
        DailyPanel.Visibility = tab == "daily" ? Visibility.Visible : Visibility.Collapsed;
        FlagsPanel.Visibility = tab == "flags" ? Visibility.Visible : Visibility.Collapsed;
        LogPanel.Visibility = tab == "log" ? Visibility.Visible : Visibility.Collapsed;

        var primary = (Style)FindResource("PrimaryButton");
        var secondary = (Style)FindResource("SecondaryButton");
        foreach (var b in new[] { TabRegister, TabDaily, TabFlags, TabLog })
            b.Style = (string)b.Tag == tab ? primary : secondary;
    }

    // ---------- daily report ----------

    private DailyReport CurrentDaily() =>
        DailyReport.Build(_facts, DayPicker.SelectedDate ?? DateTime.Today, _flags);

    private void Day_Changed(object sender, SelectionChangedEventArgs e) => ShowDaily();

    private void ShowDaily()
    {
        if (DayPicker.SelectedDate == null) return;
        var d = CurrentDaily();
        DailyPrintedGrid.ItemsSource = d.Printed;
        DailyVoidedGrid.ItemsSource = d.Voided;
        DailyFlagsGrid.ItemsSource = d.Flags;
        DailySummary.Text = $"{d.Printed.Count} printed ({Money.Currency} {Money.Format(d.PrintedCents)}), " +
                            $"{d.Voided.Count} voided, {d.DraftsCreated} new drafts, {d.Flags.Count} flagged.";
    }

    // ---------- exports ----------

    private static string? Ask(string fileName)
    {
        var dialog = new SaveFileDialog { FileName = fileName, Filter = "PDF file (*.pdf)|*.pdf", DefaultExt = ".pdf" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private static void Finish(string path, string what)
    {
        using (var c = AppDb.Open()) new AuditWriter(c).Write(Session.UserName, "REPORT_EXPORTED", what);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            MessageBox.Show("Could not create the PDF: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportRegister_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        var path = Ask($"Cheque-register-{DateTime.Today:yyyy-MM-dd}.pdf");
        if (path == null) return;
        ReportPdf.Register(path, CompanyText, Session.UserName, _facts, _flags);
        Finish(path, "Cheque register");
    });

    private void ExportDaily_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        var d = CurrentDaily();
        var path = Ask($"Daily-report-{d.Date:yyyy-MM-dd}.pdf");
        if (path == null) return;
        ReportPdf.Daily(path, CompanyText, Session.UserName, d);
        Finish(path, $"Daily report for {d.Date:yyyy-MM-dd}");
    });

    private void ExportFlags_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        var path = Ask($"Unusual-activity-{DateTime.Today:yyyy-MM-dd}.pdf");
        if (path == null) return;
        ReportPdf.Flags(path, CompanyText, Session.UserName, _flags);
        Finish(path, "Unusual activity report");
    });

    private async void ExportLog_Click(object sender, RoutedEventArgs e)
    {
        var index = PeriodBox.SelectedIndex;
        var risky = RiskyOnlyBox.IsChecked == true;
        var periodText = ((ComboBoxItem)PeriodBox.SelectedItem).Content.ToString()!;

        DateTime? since = index switch
        {
            0 => DateTime.Today.ToUniversalTime(),
            1 => DateTime.Today.AddDays(-6).ToUniversalTime(),
            2 => DateTime.Today.AddDays(-29).ToUniversalTime(),
            _ => null
        };

        var path = Ask($"Activity-log-{DateTime.Today:yyyy-MM-dd}.pdf");
        if (path == null) return;

        try
        {
            LogMessage.Text = "Creating the PDF…";
            var (entries, check) = await Task.Run(() =>
            {
                var log = new ActivityLogService(AppDb.Open);
                return (log.Query(since, risky, null, 100000), log.Verify());
            });

            ReportPdf.ActivityLog(path, CompanyText, Session.UserName, periodText, risky,
                                  entries, check.Ok, check.BrokenAtId);
            Finish(path, $"Activity log ({periodText}{(risky ? ", risky only" : "")}, {entries.Count} entries)");
            LogMessage.Text = $"Saved {entries.Count} entries.";
        }
        catch (Exception ex)
        {
            LogMessage.Text = "";
            MessageBox.Show("Could not create the PDF: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportRegisterTable_Click(object sender, RoutedEventArgs e)
        => ExportHelper.Run("Cheque-register", "Cheque register (table)", () => ExportTables.Register(_facts));

    private void ExportFlagsTable_Click(object sender, RoutedEventArgs e)
        => ExportHelper.Run("Unusual-activity", "Unusual activity (table)", () => ExportTables.Flags(_flags));

    private void ExportLogTable_Click(object sender, RoutedEventArgs e)
        => ExportHelper.Run("Activity-log", "Activity log (table)", () =>
        {
            DateTime? since = PeriodBox.SelectedIndex switch
            {
                0 => DateTime.Today.ToUniversalTime(),
                1 => DateTime.Today.AddDays(-6).ToUniversalTime(),
                2 => DateTime.Today.AddDays(-29).ToUniversalTime(),
                _ => null
            };
            var entries = new ActivityLogService(AppDb.Open).Query(since, RiskyOnlyBox.IsChecked == true, null, 100000);
            return ExportTables.Log(entries);
        });

    private async void CheckSeal_Click(object sender, RoutedEventArgs e)
    {
        if (!long.TryParse(SealEntriesBox.Text.Replace(",", "").Trim(), out var entries) || entries < 1)
        {
            SealResult.Foreground = System.Windows.Media.Brushes.Firebrick;
            SealResult.Text = "Type the number of entries printed on the PDF.";
            return;
        }

        var code = SealCodeBox.Text;
        var match = await Task.Run(() => new LogSealService(AppDb.Open).Matches(entries, code));

        SealResult.Foreground = match ? System.Windows.Media.Brushes.SeaGreen : System.Windows.Media.Brushes.Firebrick;
        SealResult.Text = match
            ? "✓ Match. The log still contains exactly the history shown on that PDF."
            : "✗ No match. Either the code was typed wrongly, or the log is different from the one on that PDF. " +
              "Check the code first. If it is right, ask who restored a backup or changed the data.";
    }
}