using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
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
            var nextWeekEnd = start.AddDays(6);
            var monthEnd = new DateTime(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month));
            var data = await Task.Run(() => (
                Printed: AppDb.Cheques().List(null, "PRINTED", 500),
                Upcoming: AppDb.Calendar().Items(start, monthEnd)
                    .Where(i => !i.IsVoid && !i.IsCleared && !i.IsReturned).ToList()));
            var printed = data.Printed;
            var upcoming = data.Upcoming;

            var waiting = printed.Where(c => c.IsWaiting).ToList();
            var cleared = printed.Where(c => c.IsCleared).ToList();
            var returned = printed.Where(c => c.IsReturned).ToList();
            var auto = printed.Where(c => c.IsAutoCleared).ToList();

            BankTickerStrip.Children.Clear();
            BankTickerStrip.Children.Add(Summary("Waiting to clear", waiting.Count, waiting.Sum(c => c.AmountCents ?? 0), "#E8590C", "#FFF1E3", "\uE823",
                () => Main?.GoTo("cheques", "WAITING"), "Waiting to clear"));
            BankTickerStrip.Children.Add(Summary("Cleared", cleared.Count, cleared.Sum(c => c.AmountCents ?? 0), "#039855", "#ECFDF3", "\uE73E",
                () => Main?.GoTo("cheques", "CLEARED"), "Cleared cheques"));
            BankTickerStrip.Children.Add(Summary("Cleared (auto)", auto.Count, auto.Sum(c => c.AmountCents ?? 0), "#6941C6", "#F4F3FF", "\uE895",
                () => Main?.GoTo("cheques", "AUTO"), "Cleared automatically, not yet confirmed"));
            BankTickerStrip.Children.Add(Summary("Returned", returned.Count, returned.Sum(c => c.AmountCents ?? 0), "#D92D20", "#FEF0EF", "\uE7A7",
                () => Main?.GoTo("cheques", "RETURNED"), "Returned cheques"));
            ForecastTickerStrip.Children.Clear();
            ForecastTickerStrip.Children.Add(ForecastSummary("Today", upcoming.Where(i => i.Date.Date == start), "#175CD3", "#EFF8FF", "\uE787"));
            ForecastTickerStrip.Children.Add(ForecastSummary("Tomorrow", upcoming.Where(i => i.Date.Date == start.AddDays(1)), "#6941C6", "#F4F3FF", "\uE787"));
            ForecastTickerStrip.Children.Add(ForecastSummary("Next 7 days", upcoming.Where(i => i.Date.Date <= nextWeekEnd), "#039855", "#ECFDF3", "\uE787"));
            ForecastTickerStrip.Children.Add(ForecastSummary("This month", upcoming, "#175CD3", "#EFF8FF", "\uE787"));
            TickerBar.Visibility = Visibility.Visible;
            GlowOnceAfterSignIn();
        }
        catch (Exception ex)
        {
            BankTickerStrip.Children.Clear();
            ForecastTickerStrip.Children.Clear();
            BankTickerStrip.Children.Add(new TextBlock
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

    private FrameworkElement Summary(string label, int count, long cents, string fore, string back, string glyph, Action open, string tip)
    {
        var total = $"{Money.Currency} {Money.Format(cents)}";
        return TickerCard(label, count, total, fore, back, glyph, open,
            $"{tip}: {count} cheque(s), {total}. Click to open them.");
    }

    // One card: a coloured icon tile, the name beside it, the count large underneath and the total on the right
    private FrameworkElement TickerCard(string label, int count, string total, string fore, string back, string glyph, Action open, string tip)
    {
        var foreColor = (Color)ColorConverter.ConvertFromString(fore);
        var backColor = (Color)ColorConverter.ConvertFromString(back);
        var foreBrush = new SolidColorBrush(foreColor);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var tile = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center,
            Background = new LinearGradientBrush(Lighten(foreColor, 0.18), foreColor, 90),
            Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Direction = 270, Opacity = 0.25, Color = foreColor },
            Child = new TextBlock
            {
                Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13,
                Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetRowSpan(tile, 2);
        grid.Children.Add(tile);

        var name = new TextBlock
        {
            Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)FindResource("TextBrush"), Margin = new Thickness(8, 0, 0, 0)
        };
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);

        var bottom = new Grid { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottom.Children.Add(new TextBlock
        {
            Text = count.ToString(CultureInfo.InvariantCulture), FontSize = 19, FontWeight = FontWeights.Bold,
            LineHeight = 22, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Foreground = foreBrush, VerticalAlignment = VerticalAlignment.Bottom
        });
        var amount = new TextBlock
        {
            Text = total, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 0, 2),
            TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom, Foreground = (Brush)FindResource("TextBrush")
        };
        Grid.SetColumn(amount, 1);
        bottom.Children.Add(amount);
        Grid.SetColumn(bottom, 1);
        Grid.SetRow(bottom, 1);
        grid.Children.Add(bottom);

        var normalBorder = new SolidColorBrush(Darken(backColor, 0.06));
        var card = new Border
        {
            Background = new LinearGradientBrush(backColor, Lighten(backColor, 0.55), new Point(0, 0), new Point(1, 1)),
            BorderBrush = normalBorder,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8, 3, 10, 3), Margin = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Direction = 270, Opacity = 0.08, Color = Color.FromRgb(0x12, 0x3B, 0x70) },
            Cursor = System.Windows.Input.Cursors.Hand, ToolTip = tip, Child = grid
        };
        System.Windows.Automation.AutomationProperties.SetName(card, $"{label}: {count}, {total}");
        card.MouseLeftButtonUp += (_, _) => open();
        card.MouseEnter += (_, _) => card.BorderBrush = foreBrush;
        card.MouseLeave += (_, _) => card.BorderBrush = normalBorder;
        return card;
    }

    private static Color Lighten(Color c, double by) => Color.FromRgb(
        (byte)(c.R + (255 - c.R) * by), (byte)(c.G + (255 - c.G) * by), (byte)(c.B + (255 - c.B) * by));

    private static Color Darken(Color c, double by) => Color.FromRgb(
        (byte)(c.R * (1 - by)), (byte)(c.G * (1 - by)), (byte)(c.B * (1 - by)));

    private MainWindow? Main => Window.GetWindow(this) as MainWindow;

    private FrameworkElement ForecastSummary(string label, IEnumerable<CalendarItem> items, string fore, string back, string glyph)
    {
        var rows = items.ToList();
        var total = $"{Money.Currency} {Money.Format(rows.Sum(i => i.AmountCents))}";
        return TickerCard(label, rows.Count, total, fore, back, glyph, () => Main?.GoTo("calendar"),
            $"{label}: {rows.Count} cheque(s), {total}. Includes planned payments and cheques dated for this period.");
    }

    private void Backup_Click(object sender, RoutedEventArgs e) => Main?.GoTo("backup");
    private void Calendar_Click(object sender, RoutedEventArgs e) => Main?.GoTo("calendar");

    // "+ Add a planned payment": the form opens here; the list refreshes after saving
    private void AddPlan_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.CalendarEdit, this)) return;
        var win = new PlannedPaymentWindow(null) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true)
        {
            _ = LoadDueAsync();
            Main?.RefreshNotifications();
        }
    }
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
                DueScroll.Visibility = Visibility.Collapsed;
                DueList.ItemsSource = null;
                return;
            }

            DueEmpty.Visibility = Visibility.Collapsed;
            DueScroll.Visibility = Visibility.Visible;
            DueTitle.Text = due.Any(i => i.Kind == CalendarItem.Overdue) ? "Payments need attention" : "Payments due soon";
            DueSummary.Text = CalendarRules.ReminderText(due);
            // Only the three most urgent (the oldest first); "See all" opens the calendar
            DueList.ItemsSource = due.OrderBy(i => i.Date).ToList();     // all of them: the card scrolls when there are many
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
