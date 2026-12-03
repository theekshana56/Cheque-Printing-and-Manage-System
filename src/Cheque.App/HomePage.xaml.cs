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

    // ===== Cheques at the bank: a still bar under the title, read at a glance after signing in =====

    private async Task LoadTickerAsync()
    {
        try
        {
            var printed = await Task.Run(() => AppDb.Cheques().List(null, "PRINTED", 500));
            if (printed.Count == 0) { TickerBar.Visibility = Visibility.Collapsed; return; }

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
            TickerBar.Visibility = Visibility.Visible;
        }
        catch { TickerBar.Visibility = Visibility.Collapsed; /* the bar is extra */ }
    }

    // Two short lines, so every part fits in its share of the bar: the name above, the count and the total below.
    // On a narrow window the text ends with "…"; the tooltip always shows all of it.
    private FrameworkElement Summary(string label, int count, long cents, string fore, string back, string status)
    {
        var total = $"{Money.Currency} {Money.Format(cents)}";
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock
        {
            Text = label.ToUpperInvariant(), FontSize = 10, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)FindResource("TextSecondaryBrush")
        });
        var line = new DockPanel { Margin = new Thickness(0, 1, 0, 0) };
        var chip = Chip(count.ToString(CultureInfo.InvariantCulture), fore, back, 0);
        chip.Padding = new Thickness(6, 0, 6, 0);
        DockPanel.SetDock(chip, Dock.Left);
        line.Children.Add(chip);
        line.Children.Add(new TextBlock
        {
            Text = total, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)new BrushConverter().ConvertFromString(fore)!
        });
        panel.Children.Add(line);
        return Clickable(panel, () => Main?.GoTo("cheques", status),
                         $"{label}: {count} cheque(s), {total}. Click to open them.");
    }

    private static Border Chip(string text, string fore, string back, double gap) => new()
    {
        Background = (Brush)new BrushConverter().ConvertFromString(back)!,
        CornerRadius = new CornerRadius(5),
        Padding = new Thickness(8, 2, 8, 2),
        Margin = new Thickness(gap, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text, FontSize = 12, FontWeight = FontWeights.Bold,
            Foreground = (Brush)new BrushConverter().ConvertFromString(fore)!
        }
    };

    // Each piece of the bar: a thin line before it, a hand pointer, and a click
    private FrameworkElement Clickable(FrameworkElement content, Action open, string tip)
    {
        var wrap = new DockPanel { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = tip };
        var bar = new Border { Width = 1, Height = 24, Background = (Brush)FindResource("LineBrush"), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(bar, Dock.Left);
        wrap.Children.Add(bar);
        content.Margin = new Thickness(0, 0, 10, 0);
        wrap.Children.Add(content);
        wrap.MouseLeftButtonUp += (_, _) => open();
        return wrap;
    }

    private MainWindow? Main => Window.GetWindow(this) as MainWindow;

    private void Write_Click(object sender, RoutedEventArgs e)
    {
        if (Perms.Check(Permissions.ChequeWrite, this)) Main?.GoTo("cheques", writeNew: true);
    }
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
            DueSummary.Text = CalendarRules.ReminderText(due);
            DueList.ItemsSource = due.Take(30).ToList();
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
        DateText.Text = DateTime.Today.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture);
        GreetingText.Text = $"{Greeting()}, {Session.DisplayName}";

        // The Accountant has three number tiles, the Admin four
        AdminTiles.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        AttentionColumn.Width = isAdmin ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        HealthCard.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        RecentCard.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;

        _ = LoadDueAsync();
        _ = LoadNotificationCountAsync();
        _ = LoadTickerAsync();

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

            RecentList.ItemsSource = data.Recent.Take(15).ToList();
            EmptyRecent.Visibility = data.Recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not load the dashboard: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
