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
        _ = LoadTickerAsync();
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

    // ===== Cheques at the bank =====

    private async Task LoadTickerAsync()
    {
        try
        {
            var printed = await Task.Run(() => Db.Cheques().List(null, "PRINTED", 500));
            if (printed.Count == 0) { TickerBar.IsVisible = false; return; }

            var waiting = printed.Where(c => c.IsWaiting).ToList();
            var cleared = printed.Where(c => c.IsCleared).ToList();
            var returned = printed.Where(c => c.IsReturned).ToList();

            TickerStrip.Children.Clear();
            TickerStrip.Children.Add(Summary("Waiting to clear", waiting.Count, waiting.Sum(c => c.AmountCents ?? 0), "#B54708", "#FFF4E5", "WAITING"));
            TickerStrip.Children.Add(Summary("Cleared", cleared.Count, cleared.Sum(c => c.AmountCents ?? 0), "#175CD3", "#EFF8FF", "CLEARED"));
            // Taken as cleared automatically and not confirmed yet: the Admin glances at these
            var auto = printed.Where(c => c.IsAutoCleared).ToList();
            if (auto.Count > 0)
                TickerStrip.Children.Add(Summary("Cleared (auto)", auto.Count, auto.Sum(c => c.AmountCents ?? 0), "#2E90FA", "#F5FAFF", "AUTO"));
            TickerStrip.Children.Add(Summary("Returned", returned.Count, returned.Sum(c => c.AmountCents ?? 0), "#B42318", "#FEF3F2", "RETURNED"));
            TickerBar.IsVisible = true;
        }
        catch { TickerBar.IsVisible = false; /* the bar is extra */ }
    }

    // One part of the bar: the name, the number in a coloured chip and the total; a click opens that list
    private Control Summary(string label, int count, long cents, string fore, string back, string status)
    {
        var panel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        panel.Children.Add(new TextBlock
        {
            Text = label.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeight.SemiBold,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Foreground = Brush.Parse("#475467")
        });
        panel.Children.Add(new Border
        {
            Background = Brush.Parse(back), CornerRadius = new Avalonia.CornerRadius(5), Padding = new Avalonia.Thickness(8, 2),
            Margin = new Avalonia.Thickness(8, 0, 0, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = count.ToString(CultureInfo.InvariantCulture), FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Brush.Parse(fore)
            }
        });
        panel.Children.Add(new TextBlock
        {
            Text = $"{Money.Currency} {Money.Format(cents)}", FontSize = 12, FontWeight = FontWeight.SemiBold,
            Margin = new Avalonia.Thickness(8, 0, 0, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Foreground = Brush.Parse(fore)
        });

        // A thin line before each part, a hand pointer, and a click
        var part = new Border
        {
            BorderBrush = Brush.Parse("#EAECF0"), BorderThickness = new Avalonia.Thickness(1, 0, 0, 0),
            Background = Brushes.Transparent, Padding = new Avalonia.Thickness(16, 0), Margin = new Avalonia.Thickness(8, 6, 0, 6),
            Cursor = new Cursor(StandardCursorType.Hand), Child = panel
        };
        ToolTip.SetTip(part, $"Open the {label.ToLowerInvariant()} cheques");
        part.PointerReleased += (_, _) => Main?.ShowCheques(status);
        return part;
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
