using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac.Views;

// The dashboard (the same as Windows): what is waiting today, payments due soon and the cheque form, so a
// cheque can be written and printed straight away. The Admin also sees what needs attention and the log check.
public partial class HomeView : UserControl
{

    public HomeView()
    {
        InitializeComponent();
        SetUpQuickCheque();
        AttachedToVisualTree += async (_, _) => await LoadAsync();
    }

    private MainWindow? Main => TopLevel.GetTopLevel(this) as MainWindow;

    private void Drafts_Click(object? sender, RoutedEventArgs e) => Main?.ShowCheques("DRAFT");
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

    private async Task LoadAsync()
    {
        _ = LoadDueAsync();
        _ = LoadNotificationCountAsync();
        await LoadNumbersAsync();
    }

    // The drafts count (in the greeting), the alerts and the activity log check (again after a cheque is written here)
    private async Task LoadNumbersAsync()
    {
        var isAdmin = Session.IsAdmin;
        _ = LoadTickerAsync();
        try
        {
            var data = await Task.Run(() => new DashboardService(Db.Open, Session.UserName).Load(isAdmin));
            DraftsNumber.Text = data.DraftsWaiting.ToString(CultureInfo.InvariantCulture);
            PrintedNumber.Text = data.PrintedToday.ToString(CultureInfo.InvariantCulture);
            VoidedNumber.Text = data.VoidedToday.ToString(CultureInfo.InvariantCulture);

            var notes = data.Alerts.ToList();
            if (data.BackupReminder != null) notes.Add(data.BackupReminder);
            AlertText.Text = string.Join("\n", notes.Select(a => "•  " + a));
            AlertBox.IsVisible = notes.Count > 0;

            if (!isAdmin) return;
            // The activity log check sits beside the version number, at the bottom of the window
            Main?.ShowLogCheck(data.LogOk, data.LogBrokenAt);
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
            DueEmpty.IsVisible = due.Count == 0;
            if (due.Count == 0) { DueList.ItemsSource = null; return; }
            DueTitle.Text = due.Any(i => i.Kind == CalendarItem.Overdue) ? "Payments need attention" : "Payments due soon";
            DueSummary.Text = CalendarRules.ReminderText(due);
            // Only the three most urgent (the oldest first); "Calendar" opens them all
            DueList.ItemsSource = due.OrderBy(i => i.Date).Take(3).ToList();
        }
        catch
        {
            DueSummary.Text = "The calendar could not be read just now.";
        }
    }

    // ===== Cheques at the bank =====

    private async Task LoadTickerAsync()
    {
        try
        {
            var printed = await Task.Run(() => Db.Cheques().List(null, "PRINTED", 500));
            TickerStrip.Children.Clear();
            TickerBar.IsVisible = true;              // always shown: the drafts / printed / voided chips are on it too
            if (printed.Count == 0)
            {
                TickerStrip.Children.Add(new TextBlock { Text = "No printed cheques yet.", Classes = { "hint" }, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Avalonia.Thickness(8, 0) });
                GlowOnceAfterSignIn();
                return;
            }

            var waiting = printed.Where(c => c.IsWaiting).ToList();
            var cleared = printed.Where(c => c.IsCleared).ToList();
            var returned = printed.Where(c => c.IsReturned).ToList();

            TickerStrip.Children.Add(Summary("Waiting to clear", waiting.Count, waiting.Sum(c => c.AmountCents ?? 0), "#B54708", "#FFF4E5", "WAITING"));
            TickerStrip.Children.Add(Summary("Cleared", cleared.Count, cleared.Sum(c => c.AmountCents ?? 0), "#175CD3", "#EFF8FF", "CLEARED"));
            // Taken as cleared automatically and not confirmed yet: the Admin glances at these
            var auto = printed.Where(c => c.IsAutoCleared).ToList();
            if (auto.Count > 0)
                TickerStrip.Children.Add(Summary("Cleared (auto)", auto.Count, auto.Sum(c => c.AmountCents ?? 0), "#2E90FA", "#F5FAFF", "AUTO"));
            TickerStrip.Children.Add(Summary("Returned", returned.Count, returned.Sum(c => c.AmountCents ?? 0), "#B42318", "#FEF3F2", "RETURNED"));
            TickerBar.IsVisible = true;
            GlowOnceAfterSignIn();
        }
        catch { /* the bar is extra: the chips stay */ }
    }

    // The bar's border glows blue twice when Home is first shown after signing in, so it is seen straight away
    private static WeakReference<Window>? _glowedFor;

    private void GlowOnceAfterSignIn()
    {
        if (TopLevel.GetTopLevel(this) is not Window window ||
            (_glowedFor != null && _glowedFor.TryGetTarget(out var w) && ReferenceEquals(w, window))) return;
        _glowedFor = new WeakReference<Window>(window);
        var line = TickerBar.BorderBrush;
        var blue = Brush.Parse("#2E90FA");
        TickerBar.BorderThickness = new Avalonia.Thickness(2);
        TickerBar.BorderBrush = blue;
        Avalonia.Threading.DispatcherTimer.RunOnce(() => TickerBar.BorderBrush = line, TimeSpan.FromSeconds(0.7));
        Avalonia.Threading.DispatcherTimer.RunOnce(() => TickerBar.BorderBrush = blue, TimeSpan.FromSeconds(1.4));
        Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            TickerBar.BorderBrush = line;
            TickerBar.BorderThickness = new Avalonia.Thickness(1);
        }, TimeSpan.FromSeconds(2.4));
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
            Text = $"{Money.Currency} {Money.Format(cents)}", FontSize = 14, FontWeight = FontWeight.Bold,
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
