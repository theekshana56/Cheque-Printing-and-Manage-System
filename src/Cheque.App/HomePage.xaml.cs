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

    public HomePage() { InitializeComponent(); }

    // ===== Cheques at the bank: a still bar under the title, read at a glance after signing in =====

    private async Task LoadTickerAsync()
    {
        try
        {
            var start = DateTime.Today;
            var data = await Task.Run(() => (
                Printed: AppDb.Cheques().List(null, "PRINTED", 500),
                Upcoming: AppDb.Calendar().Items(start, start.AddDays(6))
                    .Where(i => !i.IsVoid && !i.IsCleared && !i.IsReturned).ToList()));
            var printed = data.Printed;
            var upcoming = data.Upcoming;

            var waiting = printed.Where(c => c.IsWaiting).ToList();
            var cleared = printed.Where(c => c.IsCleared).ToList();
            var returned = printed.Where(c => c.IsReturned).ToList();
            var auto = printed.Where(c => c.IsAutoCleared).ToList();

            TickerStrip.Children.Clear();
            TickerStrip.Children.Add(Summary("Waiting to clear", waiting.Count, waiting.Sum(c => c.AmountCents ?? 0), "#B54708", "#FFF4E5",
                () => Main?.GoTo("cheques", "WAITING"), "Waiting to clear"));
            TickerStrip.Children.Add(Summary("Cleared", cleared.Count, cleared.Sum(c => c.AmountCents ?? 0), "#175CD3", "#EFF8FF",
                () => Main?.GoTo("cheques", "CLEARED"), "Cleared cheques"));
            TickerStrip.Children.Add(Summary("Cleared (auto)", auto.Count, auto.Sum(c => c.AmountCents ?? 0), "#2E90FA", "#F5FAFF",
                () => Main?.GoTo("cheques", "AUTO"), "Cleared automatically, not yet confirmed"));
            TickerStrip.Children.Add(Summary("Returned", returned.Count, returned.Sum(c => c.AmountCents ?? 0), "#B42318", "#FEF3F2",
                () => Main?.GoTo("cheques", "RETURNED"), "Returned cheques"));
            TickerStrip.Children.Add(ForecastSummary("Today", upcoming.Where(i => i.Date.Date == start)));
            TickerStrip.Children.Add(ForecastSummary("Tomorrow", upcoming.Where(i => i.Date.Date == start.AddDays(1))));
            TickerStrip.Children.Add(ForecastSummary("Next 7 days", upcoming));
            TickerBar.Visibility = Visibility.Visible;
            GlowOnceAfterSignIn();
        }
        catch (Exception ex)
        {
            TickerStrip.Children.Clear();
            TickerStrip.Children.Add(new TextBlock
            {
                Text = "Bank and upcoming cheque totals could not be loaded: " + ex.Message,
                FontSize = 12, Margin = new Thickness(12, 0, 8, 0),
                Foreground = (Brush)FindResource("DangerBrush"), VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = ex.Message
            });
            TickerBar.Visibility = Visibility.Visible;
        }
    }

    // The bar's border glows blue twice when Home is first shown after signing in, so it is seen straight away
    private static WeakReference<Window>? _glowedFor;

    private void GlowOnceAfterSignIn()
    {
        var window = Window.GetWindow(this);
        if (window == null || (_glowedFor != null && _glowedFor.TryGetTarget(out var w) && ReferenceEquals(w, window))) return;
        _glowedFor = new WeakReference<Window>(window);

        var blue = Color.FromRgb(0x2E, 0x90, 0xFA);
        var line = ((SolidColorBrush)FindResource("LineBrush")).Color;
        var brush = new SolidColorBrush(blue);
        TickerBar.BorderBrush = brush;
        TickerBar.BorderThickness = new Thickness(2);
        var glow = new System.Windows.Media.Animation.ColorAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(0.3) };
        glow.KeyFrames.Add(new System.Windows.Media.Animation.LinearColorKeyFrame(line, TimeSpan.FromSeconds(0.6)));
        glow.KeyFrames.Add(new System.Windows.Media.Animation.LinearColorKeyFrame(blue, TimeSpan.FromSeconds(1.2)));
        glow.KeyFrames.Add(new System.Windows.Media.Animation.LinearColorKeyFrame(line, TimeSpan.FromSeconds(2.4)));
        glow.Completed += (_, _) =>
        {
            TickerBar.BorderBrush = (Brush)FindResource("LineBrush");
            TickerBar.BorderThickness = new Thickness(1);
        };
        brush.BeginAnimation(SolidColorBrush.ColorProperty, glow);
    }

    // Two short lines, so every part fits in its share of the bar: the name above, the count and the total below.
    // On a narrow window the text ends with "…"; the tooltip always shows all of it.
    private FrameworkElement Summary(string label, int count, long cents, string fore, string back, Action open, string tip)
    {
        var total = $"{Money.Currency} {Money.Format(cents)}";
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock
        {
            Text = label.ToUpperInvariant(), FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)FindResource("TextSecondaryBrush")
        });
        var line = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        var chip = Chip(count.ToString(CultureInfo.InvariantCulture), fore, back, 0);
        chip.Padding = new Thickness(7, 1, 7, 1);
        DockPanel.SetDock(chip, Dock.Left);
        line.Children.Add(chip);
        line.Children.Add(new TextBlock
        {
            Text = total, FontSize = 14, FontWeight = FontWeights.Bold, Margin = new Thickness(5, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)new BrushConverter().ConvertFromString(fore)!
        });
        panel.Children.Add(line);
        return Clickable(panel, open, $"{tip}: {count} cheque(s), {total}. Click to open them.");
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
        var bar = new Border { Width = 1, Height = 32, Background = (Brush)FindResource("LineBrush"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(bar, Dock.Left);
        wrap.Children.Add(bar);
        content.Margin = new Thickness(0, 0, 4, 0);
        wrap.Children.Add(content);
        wrap.MouseLeftButtonUp += (_, _) => open();
        return wrap;
    }

    private MainWindow? Main => Window.GetWindow(this) as MainWindow;

    private FrameworkElement ForecastSummary(string label, IEnumerable<CalendarItem> items)
    {
        var rows = items.ToList();
        var total = $"{Money.Currency} {Money.Format(rows.Sum(i => i.AmountCents))}";
        var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new TextBlock
        {
            Text = label.ToUpperInvariant(), FontSize = 12, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)FindResource("TextSecondaryBrush")
        });
        var line = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        var chip = Chip(rows.Count.ToString(CultureInfo.InvariantCulture), "#175CD3", "#EFF8FF", 0);
        chip.Padding = new Thickness(7, 1, 7, 1);
        DockPanel.SetDock(chip, Dock.Left);
        line.Children.Add(chip);
        line.Children.Add(new TextBlock
        {
            Text = total, FontSize = 14, FontWeight = FontWeights.Bold, Margin = new Thickness(5, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("AccentBrush")
        });
        content.Children.Add(line);
        return Clickable(content, () => Main?.GoTo("calendar"),
            $"{label}: {rows.Count} cheque(s), {total}. Includes planned payments and cheques dated for this period.");
    }

    private void Backup_Click(object sender, RoutedEventArgs e) => Main?.GoTo("backup");
    private void Calendar_Click(object sender, RoutedEventArgs e) => Main?.GoTo("calendar");
    private void Notifications_Click(object sender, RoutedEventArgs e) => Main?.GoTo("notifications");
    private void Activity_Click(object sender, RoutedEventArgs e) => Main?.GoTo("activity");

    // The first few payments from the calendar that need doing soon
    private async Task LoadDueAsync()
    {
        try
        {
            var due = await Task.Run(() => AppDb.Calendar().DueSoon(DateTime.Today));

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
            // Only the three most urgent (the oldest first); "See all" opens the calendar
            DueList.ItemsSource = due.OrderBy(i => i.Date).Take(3).ToList();
        }
        catch
        {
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
        SetUpQuickCheque();


        _ = LoadDueAsync();
        _ = LoadNotificationCountAsync();
        await LoadNumbersAsync(isAdmin);
    }

    // The drafts count (in the banner), the alerts and the activity log check (again after a cheque is written here)
    private async Task LoadNumbersAsync(bool isAdmin)
    {
        _ = LoadTickerAsync();
        try
        {
            var data = await Task.Run(() => new DashboardService(AppDb.Open, Session.UserName).Load(isAdmin));
            Main?.ShowDashboardCounts(data.DraftsWaiting, data.PrintedToday, data.VoidedToday);

            var notes = data.Alerts.ToList();
            if (data.BackupReminder != null) notes.Add(data.BackupReminder);
            AlertText.Text = string.Join("\n", notes.Select(a => "•  " + a));
            AlertBox.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (!isAdmin) return;


            // The activity log check sits beside the version number, at the bottom of the window
            Main?.ShowLogCheck(data.LogOk, data.LogBrokenAt);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not load the dashboard: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
