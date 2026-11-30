using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Core;

namespace Cheque.Mac.Views;

// The Admin's view of everything done, with a check that no entry was changed or removed (the same chain as Windows)
public partial class ActivityLogView : UserControl
{
    private int _version;          // results from an older, outdated search are ignored

    private record LoadResult(List<ActivityEntry> Entries, bool Verified, bool Ok, long? BrokenAt);

    public ActivityLogView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => _ = ReloadAsync(true);
    }

    private void Refresh_Click(object? sender, RoutedEventArgs e) => _ = ReloadAsync(true);

    private void Range_Changed(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true }) _ = ReloadAsync(false);
    }

    private void Filter_Changed(object? sender, RoutedEventArgs e) => _ = ReloadAsync(false);
    private void Search_Changed(object? sender, TextChangedEventArgs e) => _ = ReloadAsync(false);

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
        var text = SearchBox.Text ?? "";
        try
        {
            var result = await Task.Run(() =>
            {
                var svc = Db.ActivityLog();
                var entries = svc.Query(since, riskyOnly, text);
                if (!verify) return new LoadResult(entries, false, true, null);
                var v = svc.Verify();
                return new LoadResult(entries, true, v.Ok, v.BrokenAtId);
            });
            if (mine != _version) return;           // a newer search is already running

            LogGrid.ItemsSource = result.Entries;
            var risky = result.Entries.Count(x => x.IsRisky);
            SummaryText.Text = $"{result.Entries.Count} entries · {risky} need attention";
            EmptyText.IsVisible = result.Entries.Count == 0;
            EmptyText.Text = text.Trim().Length > 0 || riskyOnly ? "No entries match your filters." : "Nothing has happened in this period.";

            if (result.Verified)
            {
                VerifiedBanner.IsVisible = result.Ok;
                TamperBanner.IsVisible = !result.Ok;
                TamperText.Text = $"⚠  The log has been altered at entry #{result.BrokenAt}. Do not trust entries from that point on.";
            }
        }
        catch (Exception ex) { SummaryText.Text = "Could not load the activity log: " + ex.Message; }
    }
}
