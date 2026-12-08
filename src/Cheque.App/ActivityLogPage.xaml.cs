using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;

namespace Cheque.App;

public partial class ActivityLogPage : UserControl
{
    private int _version;     // ignore results from older, outdated searches

    private record LoadResult(List<ActivityEntry> Entries, bool Verified, bool Ok, long? BrokenAt);

    public ActivityLogPage() { InitializeComponent(); }

    private void Page_Loaded(object sender, RoutedEventArgs e) => _ = ReloadAsync(true);
    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = ReloadAsync(true);

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) _ = ReloadAsync(false);
    }

    private DateTime? FromUtc()
    {
        if (RangeToday.IsChecked == true) return DateTime.Today.ToUniversalTime();
        if (Range7.IsChecked == true) return DateTime.Today.AddDays(-6).ToUniversalTime();
        if (Range30.IsChecked == true) return DateTime.Today.AddDays(-29).ToUniversalTime();
        return null;
    }

    private async Task ReloadAsync(bool verify)
    {
        var mine = ++_version;
        var since = FromUtc();
        var riskyOnly = RiskyCheck.IsChecked == true;
        var text = SearchBox.Text;

        try
        {
            var result = await Task.Run(() =>
            {
                var svc = AppDb.ActivityLog();
                var entries = svc.Query(since, riskyOnly, text);
                if (!verify) return new LoadResult(entries, false, true, null);
                var v = svc.Verify();
                return new LoadResult(entries, true, v.Ok, v.BrokenAtId);
            });

            if (mine != _version) return;   // a newer search is already running

            // Mark the first entry of each day (the list is newest first) and how many that day has
            ActivityEntry? head = null;
            foreach (var entry in result.Entries)
            {
                if (head == null || entry.When.Date != head.When.Date) { head = entry; entry.StartsDay = true; }
                head.DayCount++;
            }
            LogGrid.ItemsSource = result.Entries;

            var risky = result.Entries.FindAll(x => x.IsRisky).Count;
            SummaryText.Text = $"{result.Entries.Count} entries · {risky} need attention";

            EmptyText.Visibility = result.Entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = (text.Trim().Length > 0 || riskyOnly)
                ? "No entries match your filters."
                : "Nothing has happened in this period.";

            if (result.Verified)
            {
                VerifiedBanner.Visibility = result.Ok ? Visibility.Visible : Visibility.Collapsed;
                TamperBanner.Visibility = result.Ok ? Visibility.Collapsed : Visibility.Visible;
                TamperText.Text = $"⚠  The log has been altered at entry #{result.BrokenAt}. " +
                                  "Do not trust entries from that point on.";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not load the activity log: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}