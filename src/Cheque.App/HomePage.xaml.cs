using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class HomePage : UserControl
{
    private int _drafts = -1;
    private int _due = -1;

    public HomePage() { InitializeComponent(); }

    private MainWindow? Main => Window.GetWindow(this) as MainWindow;

    private void Write_Click(object sender, RoutedEventArgs e) => Main?.GoTo("cheques", writeNew: true);
    private void Drafts_Click(object sender, RoutedEventArgs e) => Main?.GoTo("cheques", "DRAFT");
    private void Find_Click(object sender, RoutedEventArgs e) => Main?.OpenFind();
    private void Backup_Click(object sender, RoutedEventArgs e) => Main?.GoTo("backup");
    private void Calendar_Click(object sender, RoutedEventArgs e) => Main?.GoTo("calendar");
    private void Notifications_Click(object sender, RoutedEventArgs e) => Main?.GoTo("notifications");
    private void Activity_Click(object sender, RoutedEventArgs e) => Main?.GoTo("activity");

    // The number tiles open the matching list
    private void Tile_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var tag = (string)((FrameworkElement)sender).Tag;
        if (tag == "activity") Main?.GoTo("activity");
        else Main?.GoTo("cheques", tag);
    }

    private static string Greeting()
    {
        var hour = DateTime.Now.Hour;
        return hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
    }

    // The line under the greeting: what needs doing today, in a few words
    private void ShowSummary()
    {
        if (_drafts < 0 || _due < 0) return;
        var parts = new List<string>();
        if (_drafts > 0) parts.Add($"{_drafts} {(_drafts == 1 ? "draft is" : "drafts are")} waiting to print");
        if (_due > 0) parts.Add($"{_due} {(_due == 1 ? "payment is" : "payments are")} due soon");
        SummaryText.Text = parts.Count == 0
            ? "Everything is up to date. Nothing is waiting for you."
            : string.Join(", and ", parts) + ".";
    }

    // The first few payments from the calendar that need doing soon
    private async Task LoadDueAsync()
    {
        try
        {
            var due = await Task.Run(() => AppDb.Calendar().DueSoon(DateTime.Today));
            _due = due.Count;
            ShowSummary();

            if (due.Count == 0)
            {
                DueTitle.Text = "Payments due soon";
                DueSummary.Text = "From the payment calendar.";
                DueEmpty.Visibility = Visibility.Visible;
                DueList.ItemsSource = null;
                return;
            }

            DueEmpty.Visibility = Visibility.Collapsed;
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
            var count = await Task.Run(() => AppDb.Notifications().UnreadCount());
            NotifyHint.Text = count == 0 ? "Reminders and program updates" : $"{count} new";
            NotifyHint.Foreground = count == 0 ? (Brush)FindResource("TextMutedBrush") : (Brush)FindResource("AccentBrush");
        }
        catch { /* only a hint */ }
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        var isAdmin = Session.Role == "admin";
        DateText.Text = DateTime.Today.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture).ToUpperInvariant();
        GreetingText.Text = $"{Greeting()}, {Session.DisplayName}";

        // The Accountant has three number tiles, the Admin four
        AdminTiles.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        AttentionColumn.Width = isAdmin ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        HealthCard.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        RecentCard.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;

        _ = LoadDueAsync();
        _ = LoadNotificationCountAsync();

        try
        {
            var data = await Task.Run(() => new DashboardService(AppDb.Open, Session.UserName).Load(isAdmin));

            _drafts = data.DraftsWaiting;
            ShowSummary();
            DraftsNumber.Text = data.DraftsWaiting.ToString();
            PrintedNumber.Text = data.PrintedToday.ToString();
            PrintedSub.Text = data.PrintedTodayCents > 0 ? $"{Money.Currency} {Money.Format(data.PrintedTodayCents)}" : "";
            VoidedNumber.Text = data.VoidedToday.ToString();

            var notes = data.Alerts.ToList();
            if (data.BackupReminder != null) notes.Add(data.BackupReminder);
            if (notes.Count > 0)
            {
                AlertText.Text = string.Join("\n", notes.Select(a => "•  " + a));
                AlertBox.Visibility = Visibility.Visible;
            }

            if (!isAdmin) return;

            AttentionNumber.Text = data.NeedAttentionToday.ToString();
            if (data.NeedAttentionToday > 0)
                AttentionNumber.Foreground = new SolidColorBrush(Color.FromRgb(0xB5, 0x47, 0x08));
            else
                AttentionNumber.ClearValue(TextBlock.ForegroundProperty);

            if (data.LogOk)
            {
                LogStatusText.Text = "Verified: nothing has been changed";
                LogStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x02, 0x7A, 0x48));
            }
            else
            {
                LogStatusText.Text = $"Altered at entry #{data.LogBrokenAt}";
                LogStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18));
                HealthIcon.Background = new SolidColorBrush(Color.FromRgb(0xFE, 0xF3, 0xF2));
                HealthGlyph.Text = "";
                HealthGlyph.Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18));
            }

            RecentList.ItemsSource = data.Recent.Take(6).ToList();
            EmptyRecent.Visibility = data.Recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not load the dashboard: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
