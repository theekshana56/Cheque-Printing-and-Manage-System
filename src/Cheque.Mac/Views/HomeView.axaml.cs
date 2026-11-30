using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac.Views;

// The dashboard (the same numbers as Windows): what is waiting today, payments due soon, and for the Admin
// what needs attention and the latest activity
public partial class HomeView : UserControl
{
    private int _drafts = -1;
    private int _due = -1;

    public HomeView()
    {
        InitializeComponent();
        var hour = DateTime.Now.Hour;
        GreetingText.Text = $"{(hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening")}, {Session.DisplayName}";
        SummaryText.Text = DateTime.Today.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture);
        AttentionTile.IsVisible = Session.IsAdmin;
        RecentCard.IsVisible = Session.IsAdmin;
        if (!Session.IsAdmin) Tiles.ColumnDefinitions[6].Width = new GridLength(0);
        AttachedToVisualTree += async (_, _) => await LoadAsync();
    }

    private MainWindow? Main => TopLevel.GetTopLevel(this) as MainWindow;

    private void Write_Click(object? sender, RoutedEventArgs e) => Main?.ShowCheques(null, writeNew: true);
    private void Drafts_Click(object? sender, RoutedEventArgs e) => Main?.ShowCheques("DRAFT");
    private void Find_Click(object? sender, RoutedEventArgs e) => Main?.OpenFindWindow();
    private void Backup_Click(object? sender, RoutedEventArgs e) => Main?.ShowPage("backup");
    private void Calendar_Click(object? sender, RoutedEventArgs e) => Main?.ShowPage("calendar");
    private void Notifications_Click(object? sender, RoutedEventArgs e) => Main?.ShowPage("notifications");
    private void Activity_Click(object? sender, RoutedEventArgs e) => Main?.ShowPage("activity");

    private void Tile_Released(object? sender, PointerReleasedEventArgs e)
    {
        if ((sender as Control)?.Tag is not string tag) return;
        if (tag == "activity") Main?.ShowPage("activity");
        else Main?.ShowCheques(tag);
    }

    private void ShowSummary()
    {
        if (_drafts < 0 || _due < 0) return;
        var parts = new List<string>();
        if (_drafts > 0) parts.Add($"{_drafts} {(_drafts == 1 ? "draft is" : "drafts are")} waiting to print");
        if (_due > 0) parts.Add($"{_due} {(_due == 1 ? "payment is" : "payments are")} due soon");
        SummaryText.Text = DateTime.Today.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture) + "   ·   " +
                           (parts.Count == 0 ? "Everything is up to date." : string.Join(", and ", parts) + ".");
    }

    private async Task LoadAsync()
    {
        var isAdmin = Session.IsAdmin;
        _ = LoadDueAsync();
        _ = LoadNotificationCountAsync();
        try
        {
            var data = await Task.Run(() => new DashboardService(Db.Open, Session.UserName).Load(isAdmin));
            _drafts = data.DraftsWaiting;
            ShowSummary();
            DraftsNumber.Text = data.DraftsWaiting.ToString(CultureInfo.InvariantCulture);
            PrintedNumber.Text = data.PrintedToday.ToString(CultureInfo.InvariantCulture);
            PrintedSub.Text = data.PrintedTodayCents > 0 ? $"{Money.Currency} {Money.Format(data.PrintedTodayCents)}" : "";
            VoidedNumber.Text = data.VoidedToday.ToString(CultureInfo.InvariantCulture);

            var notes = data.Alerts.ToList();
            if (data.BackupReminder != null) notes.Add(data.BackupReminder);
            AlertText.Text = string.Join("\n", notes.Select(a => "•  " + a));
            AlertBox.IsVisible = notes.Count > 0;

            if (!isAdmin) return;
            AttentionNumber.Text = data.NeedAttentionToday.ToString(CultureInfo.InvariantCulture);
            if (data.NeedAttentionToday > 0) AttentionNumber.Foreground = Brush.Parse("#B54708");
            LogStatusText.Text = data.LogOk ? "✓ Activity log verified: nothing has been changed" : $"⚠ Activity log altered at entry #{data.LogBrokenAt}";
            LogStatusText.Foreground = Brush.Parse(data.LogOk ? "#027A48" : "#B42318");
            RecentList.ItemsSource = data.Recent.Take(2).ToList();
            EmptyRecent.IsVisible = data.Recent.Count == 0;
        }
        catch (Exception ex)
        {
            AlertText.Text = "Could not load the dashboard: " + ex.Message;
            AlertBox.IsVisible = true;
        }
    }

    private async Task LoadDueAsync()
    {
        try
        {
            var due = await Task.Run(() => Db.Calendar().DueSoon(DateTime.Today));
            _due = due.Count;
            ShowSummary();
            DueEmpty.IsVisible = due.Count == 0;
            if (due.Count == 0) { DueList.ItemsSource = null; return; }
            DueTitle.Text = due.Any(i => i.Kind == CalendarItem.Overdue) ? "Payments need attention" : "Payments due soon";
            DueSummary.Text = CalendarRules.ReminderText(due) + (due.Count > 5 ? " Showing the first 5." : "");
            DueList.ItemsSource = due.Take(5).ToList();
        }
        catch
        {
            _due = 0;
            ShowSummary();
            DueSummary.Text = "The calendar could not be read just now.";
        }
    }

    private async Task LoadNotificationCountAsync()
    {
        try
        {
            var count = await Task.Run(() => Db.Notifications().UnreadCount());
            NotifyHint.Text = count == 0 ? "Notifications" : $"Notifications  ({count} new)";
        }
        catch { /* only a hint */ }
    }
}
