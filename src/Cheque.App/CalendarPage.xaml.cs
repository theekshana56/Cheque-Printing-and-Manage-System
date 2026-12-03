using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using UniformGrid = System.Windows.Controls.Primitives.UniformGrid;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class CalendarPage : UserControl
{
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    // The first of the three months shown: last month, so this month is in the middle
    private DateTime _month = MiddleOf(DateTime.Today);

    private static DateTime MiddleOf(DateTime day) => new DateTime(day.Year, day.Month, 1).AddMonths(-1);
    private DateTime _selected = DateTime.Today;
    private DateTime _firstCell;
    private List<CalendarItem> _items = new();

    // day: open on this day (from Find)
    public CalendarPage(DateTime? day = null)
    {
        InitializeComponent();
        if (day is DateTime d)
        {
            _selected = d.Date;
            _month = MiddleOf(d);
        }
    }

    private MainWindow? Main => Window.GetWindow(this) as MainWindow;

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (KeyList.Children.Count == 0)
        {
            BuildColourKey();
            if (MonthsHost.ActualWidth > 0) FitKey(MonthsHost.ActualWidth);
        }
        Reload();
    }

    // What the colours mean: the labels in a row under the months, and the colours as one thin bar that is the
    // bottom edge of the calendar card (from the card's left edge to its right, with rounded corners like the card)
    private void BuildColourKey()
    {
        var labels = new[] { "Overdue", "Today", "1–3 days", "4–7 days", "8–14 days", "15–21 days", "22+ days" };
        var rows = DueColors.Key.Select((k, i) => (DueColors.For(k.Days).Fill, i < labels.Length ? labels[i] : k.Label))
            .Append((DueColors.Paid.Strip, "Printed  \u00B7  \u2713 cleared"))
            .Append((DueColors.Returned.Strip, "Returned"))
            .Append((DueColors.Voided.Strip, "Void"))
            .ToList();

        // The bar: a piece before the first colour and after the last one reach out to the card's edges
        KeyBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        for (var i = 0; i < rows.Count; i++)
        {
            KeyList.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            KeyBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var label = new TextBlock
            {
                Text = rows[i].Item2, FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Center, Foreground = (Brush)FindResource("TextMutedBrush")
            };
            Grid.SetColumn(label, i);
            KeyList.Children.Add(label);

            var piece = new Border { Background = DueColors.Brush(rows[i].Item1), Margin = new Thickness(0, 0, i == rows.Count - 1 ? 0 : 1, 0) };
            Grid.SetColumn(piece, i + 1);
            KeyBar.Children.Add(piece);
        }
        KeyBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        var start = new Border { Background = DueColors.Brush(rows[0].Item1) };
        var end = new Border { Background = DueColors.Brush(rows[^1].Item1) };
        Grid.SetColumn(end, rows.Count + 1);
        KeyBar.Children.Add(start);
        KeyBar.Children.Add(end);
    }

    private void Reload()
    {
        Reminders.CheckSoon();          // the notifications list follows what was just done here
        try
        {
            LoadMonth();
            if (TabPlans.IsChecked == true) LoadPlans();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not load the calendar: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ===== Three months: last month, this month and next month =====

    private const int MonthsShown = 3;
    // Day boxes are about 1 cm (38) when there is room, and shrink to fit so all three months always show
    private const double MaxCell = 38, MinCell = 26;
    private double _cell = MaxCell;
    private double CellHeight => _cell;
    private double CellWidth => _cell;
    private double MonthWidth => 7 * (_cell + 4);

    private void MonthsHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || MonthsHost.ActualWidth <= 0) return;
        var fit = Math.Floor((MonthsHost.ActualWidth / MonthsShown - 16) / 7 - 4);
        var size = Math.Clamp(fit, MinCell, MaxCell);
        if (Math.Abs(size - _cell) >= 1)
        {
            _cell = size;
            if (MonthsGrid.Children.Count > 0) Render();
        }
        FitKey(MonthsHost.ActualWidth);
    }

    // The labels start at the first month's left edge and end at the last month's right edge; the colours of the
    // bar sit under their labels, and its two ends reach out to the card's edges (CardSide: the card's padding)
    private const double CardSide = 20;
    private void FitKey(double width)
    {
        var side = Math.Max(0, (width / MonthsShown - MonthWidth) / 2) + 2;
        KeyList.Margin = new Thickness(side, 10, side, 4);
        if (KeyBar.ColumnDefinitions.Count < 2) return;
        KeyBar.ColumnDefinitions[0].Width = new GridLength(side + CardSide);
        KeyBar.ColumnDefinitions[^1].Width = new GridLength(side + CardSide);
    }

    // The bar keeps the card's rounded bottom corners
    private void KeyBar_SizeChanged(object sender, SizeChangedEventArgs e)
        => KeyBar.Clip = new RectangleGeometry(new Rect(0, -12, KeyBar.ActualWidth, KeyBar.ActualHeight + 12), 11, 11);

    private DateTime FirstMonth => _month;
    private DateTime LastDayShown => _month.AddMonths(MonthsShown).AddDays(-1);

    private static DateTime FirstCellOf(DateTime month) => month.AddDays(-(((int)month.DayOfWeek + 6) % 7));

    private void LoadMonth()
    {
        _firstCell = FirstCellOf(FirstMonth);
        _items = AppDb.Calendar().Items(_firstCell, FirstCellOf(_month.AddMonths(MonthsShown - 1)).AddDays(41));

        var last = _month.AddMonths(MonthsShown - 1);
        MonthText.Text = _month.Year == last.Year
            ? $"{_month.ToString("MMMM", En)} – {last.ToString("MMMM yyyy", En)}"
            : $"{_month.ToString("MMMM yyyy", En)} – {last.ToString("MMMM yyyy", En)}";

        var shown = _items.Where(i => i.Date >= FirstMonth && i.Date <= LastDayShown).ToList();
        long Sum(params string[] kinds) => shown.Where(i => kinds.Contains(i.Kind)).Sum(i => i.AmountCents);
        var parts = new List<string>();
        if (Sum(CalendarItem.Printed) > 0) parts.Add($"{Money.Currency} {Money.Format(Sum(CalendarItem.Printed))} in printed cheques");
        if (Sum(CalendarItem.Draft) > 0) parts.Add($"{Money.Format(Sum(CalendarItem.Draft))} not printed yet");
        if (Sum(CalendarItem.Planned, CalendarItem.Overdue) > 0)
            parts.Add($"{Money.Format(Sum(CalendarItem.Planned, CalendarItem.Overdue))} planned");
        var voids = shown.Count(i => i.IsVoid);
        if (voids > 0) parts.Add($"{voids} void");
        MonthTotalText.Text = parts.Count == 0 ? "Nothing is due in these three months." : string.Join("  ·  ", parts);

        Render();
    }

    private void Render()
    {
        MonthsGrid.Children.Clear();
        // Only as many week rows as the longest of the three months needs (5 or 6), to save height
        var rows = Enumerable.Range(0, MonthsShown).Max(m => WeeksIn(_month.AddMonths(m)));
        for (var m = 0; m < MonthsShown; m++)
            MonthsGrid.Children.Add(MonthBlock(_month.AddMonths(m), rows));
        ShowDay(_selected);
    }

    // One small month: its name and total, the day names, and up to six weeks of small squares
    private static int WeeksIn(DateTime month)
        => (int)Math.Ceiling(((month.AddMonths(1).AddDays(-1) - FirstCellOf(month)).Days + 1) / 7.0);

    private FrameworkElement MonthBlock(DateTime month, int rows)
    {
        var inMonth = _items.Where(i => i.Date.Year == month.Year && i.Date.Month == month.Month).ToList();
        var paying = inMonth.Where(i => !i.IsVoid).Sum(i => i.AmountCents);
        var due = inMonth.Count(i => i.NeedsAction);

        var panel = new StackPanel { Width = MonthWidth, HorizontalAlignment = HorizontalAlignment.Center };
        // Name on the left, total on the right: one line
        var head = new DockPanel { Margin = new Thickness(2, 0, 2, 4) };
        var name = new TextBlock
        {
            Text = month.ToString("MMMM yyyy", En),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextBrush")
        };
        DockPanel.SetDock(name, Dock.Left);
        head.Children.Add(name);
        head.Children.Add(new TextBlock
        {
            Text = paying == 0 ? "Nothing due" : $"{Short(paying)}" + (due > 0 ? $" · {due} to do" : ""),
            ToolTip = paying == 0 ? null : $"{Money.Currency} {Money.Format(paying)}",
            FontSize = 10.5,
            Foreground = (Brush)FindResource("TextMutedBrush"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        panel.Children.Add(head);

        var names = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 2) };
        foreach (var n in new[] { "M", "T", "W", "T", "F", "S", "S" })
            names.Children.Add(new TextBlock
            {
                Text = n,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = (Brush)FindResource("TextMutedBrush")
            });
        panel.Children.Add(names);

        var first = FirstCellOf(month);
        var weeks = WeeksIn(month);
        var days = new UniformGrid { Columns = 7, Rows = rows };
        for (var i = 0; i < rows * 7; i++)
        {
            var day = first.AddDays(i);
            days.Children.Add(i < weeks * 7 && day.Month == month.Month
                ? Cell(day, _items.Where(x => x.Date == day).ToList())
                : new Border { Width = CellWidth, Height = CellHeight, Margin = new Thickness(2) });          // days of the next or last month stay empty
        }
        panel.Children.Add(days);
        return panel;
    }

    // A day tile. Empty days are quiet; days with payments get the colour of the most urgent one,
    // the amount in short form (13.2K), and a corner mark: how many payments, or ✓ printed / × void.
    private Border Cell(DateTime day, List<CalendarItem> items)
    {
        var isToday = day == DateTime.Today;
        var isSelected = day == _selected;
        var isPast = day < DateTime.Today;
        var isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

        var waiting = items.Where(x => x.NeedsAction).OrderBy(x => x.DaysLeft).ToList();
        var printed = items.Where(x => x.Kind == CalendarItem.Printed).ToList();
        var voids = items.Count(x => x.IsVoid);

        // Which colour the tile takes: unpaid first (by urgency), then printed, then void
        var returned = printed.Count(x => x.IsReturned);
        var shade = waiting.Count > 0 ? DueColors.For(waiting[0])
                  : returned > 0 ? DueColors.Returned
                  : printed.Count > 0 ? DueColors.Paid
                  : voids > 0 ? DueColors.Voided
                  : null;
        var amount = waiting.Count > 0 ? waiting.Sum(x => x.AmountCents) : printed.Sum(x => x.AmountCents);

        var muted = (Brush)FindResource("TextMutedBrush");
        var accent = (Brush)FindResource("AccentBrush");

        var grid = new Grid();

        // The day number (today: white on a round accent badge)
        var number = new TextBlock
        {
            Text = day.Day.ToString(En),
            FontSize = isToday ? 11.5 : 12.5,
            FontWeight = shade != null || isToday ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = isToday ? Brushes.White
                       : shade != null ? DueColors.Brush(shade.Text)
                       : isPast || isWeekend ? muted
                       : (Brush)FindResource("TextBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        FrameworkElement top = isToday
            ? new Border { Width = 21, Height = 21, CornerRadius = new CornerRadius(10.5), Background = accent, Child = number,
                           BorderThickness = new Thickness(shade != null ? 1.5 : 0), BorderBrush = Brushes.White }
            : number;

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(top);
        if (shade != null && amount > 0 && _cell >= 32)   // too small a box: the amount is in the tooltip
            stack.Children.Add(new TextBlock
            {
                Text = Short(amount),
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                Foreground = DueColors.Brush(shade.Text),
                Opacity = 0.85,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, isToday ? 0 : -1, 0, 0)
            });
        grid.Children.Add(stack);

        // Corner mark: the number of payments; or ✓ when the money has left the account (cleared), ✕ when the bank
        // sent it back or it is void. A printed cheque still waiting at the bank has no mark.
        var cleared = printed.Count(x => x.IsCleared);
        string? mark = items.Count > 1 ? items.Count.ToString(En)
                     : waiting.Count == 0 && returned > 0 ? "\u2715"
                     : waiting.Count == 0 && printed.Count > 0 && cleared == printed.Count ? "\u2713"
                     : waiting.Count == 0 && printed.Count == 0 && voids > 0 ? "\u2715"
                     : null;
        var markFaint = mark == "\u2713" && printed.Any(x => x.IsAutoCleared);   // cleared automatically: not confirmed yet
        if (mark != null)
            grid.Children.Add(new Border
            {
                MinWidth = 15,
                Height = 15,
                Padding = new Thickness(3, 0, 3, 0),
                CornerRadius = new CornerRadius(7.5),
                Background = Brushes.White,
                BorderThickness = new Thickness(1),
                BorderBrush = DueColors.Brush(shade?.Strip ?? Colors.Gray),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -6, -6, 0),     // sits on the corner, like a notification badge
                Opacity = markFaint ? 0.55 : 1,
                Child = new TextBlock
                {
                    Text = mark,
                    FontSize = 9,
                    FontWeight = FontWeights.Bold,
                    Foreground = DueColors.Brush(shade?.Strip ?? Colors.Gray),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });

        // Unpaid and also something printed that day: a small green dot at the bottom right
        if (waiting.Count > 0 && printed.Count > 0)
            grid.Children.Add(new Ellipse
            {
                Width = 6, Height = 6,
                Fill = DueColors.Brush(DueColors.Paid.Strip),
                Stroke = Brushes.White, StrokeThickness = 1,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 2, 2)
            });

        Brush restBorder = isSelected ? accent
                         : shade != null ? DueColors.Brush(shade.Strip)
                         : new SolidColorBrush(Color.FromRgb(0xEA, 0xEC, 0xF0));
        Brush restBack = shade != null ? DueColors.Brush(shade.Fill)
                       : isSelected ? (Brush)FindResource("AccentSoftBrush")
                       : Brushes.White;
        var restThickness = new Thickness(isSelected ? 2 : 1);

        var cell = new Border
        {
            Width = CellWidth,
            Height = CellHeight,
            Margin = new Thickness(2),
            CornerRadius = new CornerRadius(8),
            Cursor = Cursors.Hand,
            BorderThickness = restThickness,
            BorderBrush = restBorder,
            Background = restBack,
            Opacity = isPast && shade == null && !isSelected ? 0.75 : 1,
            Child = grid,
            ToolTip = items.Count == 0 ? null
                : day.ToString("dddd d MMM", En) + "\n" + string.Join("\n", items.Select(x => $"{x.PayeeName}  ·  {x.AmountText}  ·  {x.DaysText}"))
        };

        // Hover: a clear accent outline and a lift in colour, so it is obvious the day can be clicked
        var hoverBack = new SolidColorBrush(Color.FromRgb(0xF2, 0xF4, 0xF7));
        cell.MouseEnter += (_, _) =>
        {
            cell.BorderBrush = accent;
            cell.BorderThickness = new Thickness(2);
            if (shade == null && !isSelected) cell.Background = hoverBack;
            cell.Opacity = 1;
        };
        cell.MouseLeave += (_, _) =>
        {
            cell.BorderBrush = restBorder;
            cell.BorderThickness = restThickness;
            cell.Background = restBack;
            cell.Opacity = isPast && shade == null && !isSelected ? 0.75 : 1;
        };
        if (mark != null) Panel.SetZIndex(cell, 1);   // the corner badge stays above the next tile
        cell.MouseLeftButtonUp += (_, _) => SelectDay(day);
        AutomationPropertiesHelper(cell, day, items.Count);
        return cell;
    }

    // 13243.00 -> 13.2K, 1250000 -> 1.25M (whole rupees below 1,000)
    private static string Short(long cents)
    {
        var v = cents / 100m;
        return v >= 1_000_000m ? (v / 1_000_000m).ToString(v >= 10_000_000m ? "0.#" : "0.##", En) + "M"
             : v >= 1_000m ? (v / 1_000m).ToString(v >= 100_000m ? "0" : "0.#", En) + "K"
             : v.ToString("0", En);
    }

    private static void AutomationPropertiesHelper(UIElement cell, DateTime day, int count)
        => System.Windows.Automation.AutomationProperties.SetName(cell,
               day.ToString("d MMMM", En) + (count == 0 ? "" : $", {count} due"));

    private void SelectDay(DateTime day)
    {
        _selected = day;
        if (day < FirstMonth || day > LastDayShown)
        {
            _month = MiddleOf(day);
            Reload();
        }
        else Render();
    }

    private void ShowDay(DateTime day)
    {
        var items = _items.Where(i => i.Date == day).ToList();
        DayTitle.Text = day == DateTime.Today ? "Today, " + day.ToString("d MMMM", En) : day.ToString("dddd, d MMMM yyyy", En);
        var parts = new List<string>();
        var due = items.Count(i => i.NeedsAction);
        var printed = items.Count(i => i.Kind == CalendarItem.Printed);
        var voids = items.Count(i => i.IsVoid);
        if (due > 0) parts.Add($"{due} due");
        if (printed > 0) parts.Add($"{printed} printed");
        if (voids > 0) parts.Add($"{voids} void");
        var paying = items.Where(i => !i.IsVoid).Sum(i => i.AmountCents);
        if (paying > 0) parts.Add($"{Money.Currency} {Money.Format(paying)}");
        DayTotal.Text = string.Join("  ·  ", parts);
        items = items.OrderBy(i => i.IsVoid ? 2 : i.NeedsAction ? 0 : 1).ToList();
        DayList.ItemsSource = items;
        DayEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => MoveMonth(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => MoveMonth(1);

    private void MoveMonth(int by)
    {
        _month = _month.AddMonths(by);
        if (_selected < FirstMonth || _selected > LastDayShown)
            _selected = DateTime.Today >= FirstMonth && DateTime.Today <= LastDayShown ? DateTime.Today : _month.AddMonths(1);
        Reload();
    }

    private void Today_Click(object sender, RoutedEventArgs e)
    {
        _month = MiddleOf(DateTime.Today);
        _selected = DateTime.Today;
        Reload();
    }

    // ===== Acting on a planned payment =====

    private void WriteFor_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.ChequeWrite, this)) return;
        if (((FrameworkElement)sender).DataContext is not CalendarItem { PlannedId: long planId } item) return;

        var prefill = new ChequePrefill
        {
            PayeeId = item.PayeeId ?? 0,
            AmountCents = item.AmountCents,
            Date = item.Date < DateTime.Today ? DateTime.Today : item.Date,
            BankAccountId = item.BankAccountId
        };
        var win = new ChequeEditWindow(null, prefill) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() != true || win.SavedChequeId is not long chequeId) return;

        try { AppDb.Calendar().MarkWritten(planId, item.Date, chequeId); }
        catch (Exception ex)
        {
            MessageBox.Show("The cheque was saved, but the plan could not be updated: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Reload();

        if (win.PrintAfterSave && AppDb.Cheques().Get(chequeId) is { Status: "DRAFT" } saved) Print(saved);
    }

    private void Print(ChequeRow cheque)
    {
        // The print preview first, with its Print button, as everywhere else
        var win = new ChequePreviewWindow(cheque) { Owner = Window.GetWindow(this) };
        win.ShowDialog();
        Reload();
        if (win.WantsEdit && AppDb.Cheques().Get(cheque.Id) is { Status: "DRAFT" } draft)
        {
            var edit = new ChequeEditWindow(draft) { Owner = Window.GetWindow(this) };
            if (edit.ShowDialog() == true) Reload();
            return;
        }
        if (!win.WantsVoid) return;

        // The leaf was spoiled: void it, the same way as on the Cheques page
        var summary = $"Cheque No. {cheque.NumberText}  ·  {cheque.PayeeText}  ·  {Money.Currency} {cheque.AmountText}  ·  {cheque.BankText}";
        var voidWin = new VoidWindow("Void cheque", summary, null,
                                     (_, code, note) => AppDb.Cheques().Void(cheque.Id, code, note), null, "MISPRINT")
        { Owner = Window.GetWindow(this) };
        if (voidWin.ShowDialog() == true) Reload();
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.CalendarEdit, this)) return;
        if (((FrameworkElement)sender).DataContext is not CalendarItem { PlannedId: long planId } item) return;

        var ask = MessageBox.Show(
            $"Skip the payment to {item.PayeeName} of {item.AmountText} due on {item.DateText}?\n\n" +
            "Use this when it was paid another way or is not needed this time. You will not be reminded about this date again. " +
            "Later dates of the plan stay.",
            "Skip payment", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes) return;

        try
        {
            AppDb.Calendar().Skip(planId, item.Date, null);
            Reload();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void EditFromDay_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is CalendarItem { PlannedId: long planId }) EditPlan(planId);
    }

    private void PlanOnDay_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.CalendarEdit, this)) return;
        var win = new PlannedPaymentWindow(null, _selected < DateTime.Today ? DateTime.Today : _selected)
        { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) Reload();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.CalendarEdit, this)) return;
        var win = new PlannedPaymentWindow(null) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) Reload();
    }

    // ===== Planned payments list =====

    private void Tab_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        var plans = TabPlans.IsChecked == true;
        CalendarView.Visibility = plans ? Visibility.Collapsed : Visibility.Visible;
        PlansView.Visibility = plans ? Visibility.Visible : Visibility.Collapsed;
        Reload();
    }

    private void Stopped_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) Reload();
    }

    private void LoadPlans()
    {
        var plans = AppDb.Calendar().ListPlanned(StoppedCheck.IsChecked == true);
        PlansGrid.ItemsSource = plans;
        PlansEmpty.Visibility = plans.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var active = plans.Where(p => p.IsActive).ToList();
        var monthly = active.Sum(p => p.Repeat switch
        {
            Repeats.Weekly => p.AmountCents * 52 / 12,
            Repeats.Monthly => p.AmountCents,
            Repeats.Yearly => p.AmountCents / 12,
            _ => 0
        });
        PlansSummary.Text = active.Count == 0
            ? ""
            : $"{active.Count} active  ·  about {Money.Currency} {Money.Format(monthly)} a month in repeating payments";
    }

    private void EditPlan(long id)
    {
        if (!Perms.Check(Permissions.CalendarEdit, this)) return;
        var plan = AppDb.Calendar().GetPlanned(id);
        if (plan == null) return;
        var win = new PlannedPaymentWindow(plan) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) Reload();
    }

    private void EditPlan_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is PlannedPayment p) EditPlan(p.Id);
    }

    private void PlansGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PlansGrid.SelectedItem is PlannedPayment p && e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase)
            EditPlan(p.Id);
    }

    private void TogglePlan_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.CalendarEdit, this)) return;
        if (((FrameworkElement)sender).DataContext is not PlannedPayment p) return;
        if (p.IsActive)
        {
            var ask = MessageBox.Show($"Stop the planned payment to {p.PayeeName}? No more reminders will come for it. " +
                                      "You can resume it later.", "Stop planned payment",
                                      MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ask != MessageBoxResult.Yes) return;
        }
        try
        {
            AppDb.Calendar().SetPlannedActive(p.Id, !p.IsActive);
            Reload();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
