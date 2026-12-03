using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Cheque.Core;
using CalendarItem = Cheque.Core.CalendarItem;          // Avalonia has a CalendarItem of its own

namespace Cheque.Mac.Views;

// The payment calendar (the same as Windows): three months side by side as small day tiles coloured by days left,
// the chosen day's payments as a table under them, and the planned payments themselves
public partial class CalendarView : UserControl
{
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    // The first of the three months shown: last month, so this month is in the middle
    private DateTime _month = MiddleOf(DateTime.Today);

    private static DateTime MiddleOf(DateTime day) => new DateTime(day.Year, day.Month, 1).AddMonths(-1);
    private DateTime _selected = DateTime.Today;
    private const int MonthsShown = 3;

    // Day boxes are about 1 cm (38) when there is room, and shrink to fit so all three months always show
    private const double MaxCell = 38, MinCell = 26;
    private double _cell = MaxCell;
    private double MonthWidth => 7 * (_cell + 4);

    private DateTime FirstMonth => _month;
    private DateTime LastDayShown => _month.AddMonths(MonthsShown).AddDays(-1);
    private static DateTime FirstCellOf(DateTime month) => month.AddDays(-(((int)month.DayOfWeek + 6) % 7));   // the Monday on or before the 1st
    private List<CalendarItem> _items = new();

    public CalendarView() : this(null) { }

    public CalendarView(DateTime? day)
    {
        InitializeComponent();
        if (day is DateTime d)
        {
            _selected = d.Date;
            _month = MiddleOf(d);
        }
        BuildColourKey();
        AttachedToVisualTree += (_, _) => Reload();
    }

    private Window Owner => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("No window.");

    // What the colours mean: the labels in a row under the months, and the colours as one thin bar that is the
    // bottom edge of the calendar card (from the card's left edge to its right, with rounded corners like the card)
    private void BuildColourKey()
    {
        var labels = new[] { "Overdue", "Today", "1–3 days", "4–7 days", "8–14 days", "15–21 days", "22+ days" };
        var rows = DueColors.Key.Select((k, i) => (DueColors.For(k.Days).Fill, i < labels.Length ? labels[i] : k.Label))
            .Append((DueColors.Paid.Strip, "Printed  ·  ✓ cleared"))
            .Append((DueColors.Returned.Strip, "Returned"))
            .Append((DueColors.Voided.Strip, "Void"))
            .ToList();

        // The bar: a piece before the first colour and after the last one reach out to the card's edges
        KeyBar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(0)));
        for (var i = 0; i < rows.Count; i++)
        {
            KeyList.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            KeyBar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var label = new TextBlock
            {
                Text = rows[i].Item2, FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brush.Parse("#667085")
            };
            Grid.SetColumn(label, i);
            KeyList.Children.Add(label);

            var piece = new Border { Background = DueColors.Brush(rows[i].Item1), Margin = new Thickness(0, 0, i == rows.Count - 1 ? 0 : 1, 0) };
            Grid.SetColumn(piece, i + 1);
            KeyBar.Children.Add(piece);
        }
        KeyBar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(0)));
        var start = new Border { Background = DueColors.Brush(rows[0].Item1) };
        var end = new Border { Background = DueColors.Brush(rows[^1].Item1) };
        Grid.SetColumn(end, rows.Count + 1);
        KeyBar.Children.Add(start);
        KeyBar.Children.Add(end);
    }

    private void Reload()
    {
        Reminders.CheckSoon();          // the notifications follow what was just done here
        try
        {
            LoadMonth();
            if (TabPlans.IsChecked == true) LoadPlans();
        }
        catch (Exception ex) { MonthTotalText.Text = "Could not load the calendar: " + ex.Message; }
    }

    // ===== Month =====

    private void LoadMonth()
    {
        _items = Db.Calendar().Items(FirstCellOf(FirstMonth), FirstCellOf(LastDayShown).AddDays(6));

        MonthText.Text = FirstMonth.Year == LastDayShown.Year
            ? $"{FirstMonth.ToString("MMMM", En)} – {LastDayShown.ToString("MMMM yyyy", En)}"
            : $"{FirstMonth.ToString("MMMM yyyy", En)} – {LastDayShown.ToString("MMMM yyyy", En)}";
        var shown = _items.Where(i => i.Date >= FirstMonth && i.Date <= LastDayShown).ToList();
        long Sum(params string[] kinds) => shown.Where(i => kinds.Contains(i.Kind)).Sum(i => i.AmountCents);
        var parts = new List<string>();
        if (Sum(CalendarItem.Printed) > 0) parts.Add($"{Money.Currency} {Money.Format(Sum(CalendarItem.Printed))} in printed cheques");
        if (Sum(CalendarItem.Draft) > 0) parts.Add($"{Money.Format(Sum(CalendarItem.Draft))} not printed yet");
        if (Sum(CalendarItem.Planned, CalendarItem.Overdue) > 0) parts.Add($"{Money.Format(Sum(CalendarItem.Planned, CalendarItem.Overdue))} planned");
        var voids = shown.Count(i => i.IsVoid);
        if (voids > 0) parts.Add($"{voids} void");
        MonthTotalText.Text = parts.Count == 0 ? "Nothing is due in these three months." : string.Join("  ·  ", parts);
        ToolTip.SetTip(MonthTotalText, MonthTotalText.Text);
        Render();
    }

    private void MonthsHost_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || e.NewSize.Width <= 0) return;
        var fit = Math.Floor((e.NewSize.Width / MonthsShown - 16) / 7 - 4);
        var size = Math.Clamp(fit, MinCell, MaxCell);
        if (Math.Abs(size - _cell) >= 1)
        {
            _cell = size;
            if (MonthsGrid.Children.Count > 0) Render();
        }
        FitKey(e.NewSize.Width);
    }

    // The labels start at the first month's left edge and end at the last month's right edge; the colours of the
    // bar sit under their labels, and its two ends reach out to the card's edges (CardSide: the card's padding)
    private const double CardSide = 18;
    private void FitKey(double width)
    {
        var side = Math.Max(0, (width / MonthsShown - MonthWidth) / 2) + 2;
        KeyList.Margin = new Thickness(side, 10, side, 4);
        if (KeyBar.ColumnDefinitions.Count < 2) return;
        KeyBar.ColumnDefinitions[0].Width = new GridLength(side + CardSide);
        KeyBar.ColumnDefinitions[^1].Width = new GridLength(side + CardSide);
    }

    private static int WeeksIn(DateTime month)
        => (int)Math.Ceiling(((month.AddMonths(1).AddDays(-1) - FirstCellOf(month)).Days + 1) / 7.0);

    private void Render()
    {
        MonthsGrid.Children.Clear();
        // Only as many week rows as the longest of the three months needs (5 or 6)
        var rows = Enumerable.Range(0, MonthsShown).Max(m => WeeksIn(_month.AddMonths(m)));
        for (var m = 0; m < MonthsShown; m++)
            MonthsGrid.Children.Add(MonthBlock(_month.AddMonths(m), rows));
        ShowDay(_selected);
    }

    // One month: its name and total on one line, the day letters, and the day tiles
    private Control MonthBlock(DateTime month, int rows)
    {
        var inMonth = _items.Where(i => i.Date.Year == month.Year && i.Date.Month == month.Month).ToList();
        var paying = inMonth.Where(i => !i.IsVoid).Sum(i => i.AmountCents);
        var due = inMonth.Count(i => i.NeedsAction);

        var panel = new StackPanel { Width = MonthWidth, HorizontalAlignment = HorizontalAlignment.Center };

        var head = new DockPanel { Margin = new Thickness(2, 0, 2, 4) };
        var name = new TextBlock { Text = month.ToString("MMMM yyyy", En), FontSize = 12.5, FontWeight = FontWeight.SemiBold,
                                   Foreground = Brush.Parse("#1D2939") };
        DockPanel.SetDock(name, Dock.Left);
        head.Children.Add(name);
        var total = new TextBlock
        {
            Text = paying == 0 ? "Nothing due" : Short(paying) + (due > 0 ? $" · {due} to do" : ""),
            FontSize = 10.5, Foreground = Brush.Parse("#667085"),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        if (paying > 0) ToolTip.SetTip(total, $"{Money.Currency} {Money.Format(paying)}");
        head.Children.Add(total);
        panel.Children.Add(head);

        var names = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 2) };
        foreach (var n in new[] { "M", "T", "W", "T", "F", "S", "S" })
            names.Children.Add(new TextBlock { Text = n, FontSize = 11, FontWeight = FontWeight.SemiBold,
                                               HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brush.Parse("#667085") });
        panel.Children.Add(names);

        var first = FirstCellOf(month);
        var weeks = WeeksIn(month);
        var days = new UniformGrid { Columns = 7, Rows = rows };
        for (var i = 0; i < rows * 7; i++)
        {
            var day = first.AddDays(i);
            days.Children.Add(i < weeks * 7 && day.Month == month.Month
                ? Cell(day, _items.Where(x => x.Date == day).ToList())
                : new Border { Width = _cell, Height = _cell, Margin = new Thickness(2) });     // days of the next or last month stay empty
        }
        panel.Children.Add(days);
        return panel;
    }

    // A day tile. Empty days are quiet; days with payments get the colour of the most urgent one,
    // the amount in short form (13.2K), and a corner badge: how many payments, or ✓ cleared / ✕ returned or void.
    private Border Cell(DateTime day, List<CalendarItem> items)
    {
        var isToday = day == DateTime.Today;
        var isSelected = day == _selected;
        var isPast = day < DateTime.Today;
        var isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

        var waiting = items.Where(x => x.NeedsAction).OrderBy(x => x.DaysLeft).ToList();
        var printed = items.Where(x => x.Kind == CalendarItem.Printed).ToList();
        var voids = items.Count(x => x.IsVoid);

        var returned = printed.Count(x => x.IsReturned);
        var shade = waiting.Count > 0 ? DueColors.For(waiting[0])
                  : returned > 0 ? DueColors.Returned
                  : printed.Count > 0 ? DueColors.Paid
                  : voids > 0 ? DueColors.Voided
                  : null;
        var amount = waiting.Count > 0 ? waiting.Sum(x => x.AmountCents) : printed.Sum(x => x.AmountCents);

        IBrush muted = Brush.Parse("#667085");
        IBrush accent = Brush.Parse("#0F4C81");

        var grid = new Grid();
        var number = new TextBlock
        {
            Text = day.Day.ToString(En),
            FontSize = isToday ? 11.5 : 12.5,
            FontWeight = shade != null || isToday ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = isToday ? Brushes.White
                       : shade != null ? DueColors.Brush(shade.Text)
                       : isPast || isWeekend ? muted
                       : Brush.Parse("#1D2939"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Control top = isToday
            ? new Border { Width = 21, Height = 21, CornerRadius = new CornerRadius(10.5), Background = accent, Child = number,
                           BorderThickness = new Thickness(shade != null ? 1.5 : 0), BorderBrush = Brushes.White }
            : number;

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(top);
        if (shade != null && amount > 0 && _cell >= 32)     // too small a box: the amount is in the tooltip
            stack.Children.Add(new TextBlock
            {
                Text = Short(amount), FontSize = 9, FontWeight = FontWeight.SemiBold,
                Foreground = DueColors.Brush(shade.Text), Opacity = 0.85,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, isToday ? 0 : -1, 0, 0)
            });
        grid.Children.Add(stack);

        // ✓ only when the money has left the account (cleared); ✕ when the bank sent it back or it is void.
        // A printed cheque still waiting at the bank has no mark.
        var cleared = printed.Count(x => x.IsCleared);
        string? mark = items.Count > 1 ? items.Count.ToString(En)
                     : waiting.Count == 0 && returned > 0 ? "✕"
                     : waiting.Count == 0 && printed.Count > 0 && cleared == printed.Count ? "✓"
                     : waiting.Count == 0 && printed.Count == 0 && voids > 0 ? "✕"
                     : null;
        var markFaint = mark == "✓" && printed.Any(x => x.IsAutoCleared);     // cleared automatically: not confirmed yet
        if (mark != null)
            grid.Children.Add(new Border
            {
                MinWidth = 15, Height = 15, Padding = new Thickness(3, 0),
                CornerRadius = new CornerRadius(7.5),
                Background = Brushes.White,
                BorderThickness = new Thickness(1),
                BorderBrush = DueColors.Brush(shade?.Strip ?? Colors.Gray),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -6, -6, 0),          // sits on the corner, like a notification badge
                Opacity = markFaint ? 0.55 : 1,
                Child = new TextBlock
                {
                    Text = mark, FontSize = 9, FontWeight = FontWeight.Bold,
                    Foreground = DueColors.Brush(shade?.Strip ?? Colors.Gray),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            });

        if (waiting.Count > 0 && printed.Count > 0)            // unpaid, and something printed that day too
            grid.Children.Add(new Ellipse
            {
                Width = 6, Height = 6,
                Fill = DueColors.Brush(DueColors.Paid.Strip), Stroke = Brushes.White, StrokeThickness = 1,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 2, 2)
            });

        IBrush restBorder = isSelected ? accent : shade != null ? DueColors.Brush(shade.Strip) : Brush.Parse("#EAECF0");
        IBrush restBack = shade != null ? DueColors.Brush(shade.Fill) : isSelected ? Brush.Parse("#E8F1FA") : Brushes.White;
        var restThickness = new Thickness(isSelected ? 2 : 1);
        var restOpacity = isPast && shade == null && !isSelected ? 0.75 : 1;

        var cell = new Border
        {
            Width = _cell, Height = _cell, Margin = new Thickness(2),
            CornerRadius = new CornerRadius(8),
            Cursor = new Cursor(StandardCursorType.Hand),
            BorderThickness = restThickness, BorderBrush = restBorder, Background = restBack, Opacity = restOpacity,
            Child = grid
        };
        if (items.Count > 0)
            ToolTip.SetTip(cell, day.ToString("dddd d MMM", En) + "\n" +
                string.Join("\n", items.Select(x => $"{x.PayeeName}  ·  {x.AmountText}  ·  {x.DaysText}")));

        // Hover: an accent outline, so it is clear the day can be clicked
        IBrush hoverBack = Brush.Parse("#F2F4F7");
        cell.PointerEntered += (_, _) =>
        {
            cell.BorderBrush = accent;
            cell.BorderThickness = new Thickness(2);
            if (shade == null && !isSelected) cell.Background = hoverBack;
            cell.Opacity = 1;
        };
        cell.PointerExited += (_, _) =>
        {
            cell.BorderBrush = restBorder;
            cell.BorderThickness = restThickness;
            cell.Background = restBack;
            cell.Opacity = restOpacity;
        };
        if (mark != null) cell.ZIndex = 1;                      // the corner badge stays above the next tile
        cell.PointerReleased += (_, _) => SelectDay(day);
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
        DayList.ItemsSource = items.OrderBy(i => i.IsVoid ? 2 : i.NeedsAction ? 0 : 1).ToList();
        DayEmpty.IsVisible = items.Count == 0;
    }

    private void Prev_Click(object? sender, RoutedEventArgs e) => MoveMonth(-1);
    private void Next_Click(object? sender, RoutedEventArgs e) => MoveMonth(1);

    private void MoveMonth(int by)
    {
        _month = _month.AddMonths(by);
        if (_selected < FirstMonth || _selected > LastDayShown)       // keep the chosen day while it is still on screen
            _selected = DateTime.Today >= FirstMonth && DateTime.Today <= LastDayShown ? DateTime.Today : _month.AddMonths(1);
        Reload();
    }

    private void Today_Click(object? sender, RoutedEventArgs e)
    {
        _month = MiddleOf(DateTime.Today);
        _selected = DateTime.Today;
        Reload();
    }

    // ===== Acting on a planned payment =====

    private async void WriteFor_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.ChequeWrite, Owner)) return;
        if ((sender as Control)?.DataContext is not CalendarItem { PlannedId: long planId } item) return;
        var prefill = new ChequePrefill
        {
            PayeeId = item.PayeeId ?? 0,
            AmountCents = item.AmountCents,
            Date = item.Date < DateTime.Today ? DateTime.Today : item.Date,
            BankAccountId = item.BankAccountId
        };
        var win = new ChequeEditWindow(null, prefill);
        await win.ShowDialog(Owner);
        if (!win.Saved || win.SavedChequeId is not long chequeId) return;

        try { Db.Calendar().MarkWritten(planId, item.Date, chequeId); }
        catch (Exception ex) { await Dialogs.Warn(Owner, "The cheque was saved, but the plan could not be updated: " + ex.Message); }
        Reload();

        if (win.PrintAfterSave && Db.Cheques().Get(chequeId) is { Status: "DRAFT" } saved) await Print(saved);
    }

    private async Task Print(ChequeRow cheque)
    {
        var win = new PrintChequeWindow(cheque);
        await win.ShowDialog(Owner);
        Reload();
        if (win.WantsEdit && Db.Cheques().Get(cheque.Id) is { CanEdit: true } draft)
        {
            var edit = new ChequeEditWindow(draft);
            await edit.ShowDialog(Owner);
            if (edit.Saved) Reload();
            return;
        }
        if (!win.WantsVoid) return;

        var summary = $"Cheque No. {cheque.NumberText}  ·  {cheque.PayeeText}  ·  {Money.Currency} {cheque.AmountText}  ·  {cheque.BankText}";
        var voidWin = new VoidWindow("Void cheque", summary, null, (_, code, note) => Db.Cheques().Void(cheque.Id, code, note), null, "MISPRINT");
        await voidWin.ShowDialog(Owner);
        if (voidWin.Done) Reload();
    }

    private async void Skip_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.CalendarEdit, Owner)) return;
        if ((sender as Control)?.DataContext is not CalendarItem { PlannedId: long planId } item) return;
        if (!await Dialogs.YesNo(Owner,
                $"Skip the payment to {item.PayeeName} of {item.AmountText} due on {item.DateText}?\n\n" +
                "Use this when it was paid another way or is not needed this time. You will not be reminded about this date again. " +
                "Later dates of the plan stay.", "Skip payment")) return;
        try
        {
            Db.Calendar().Skip(planId, item.Date, null);
            Reload();
        }
        catch (Exception ex) { await Dialogs.Warn(Owner, ex.Message); }
    }

    private async void EditFromDay_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is CalendarItem { PlannedId: long planId }) await EditPlan(planId);
    }

    private async void PlanOnDay_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.CalendarEdit, Owner)) return;
        var win = new PlannedPaymentWindow(null, _selected < DateTime.Today ? DateTime.Today : _selected);
        await win.ShowDialog(Owner);
        if (win.Saved) Reload();
    }

    private async void Add_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.CalendarEdit, Owner)) return;
        var win = new PlannedPaymentWindow(null);
        await win.ShowDialog(Owner);
        if (win.Saved) Reload();
    }

    // ===== Planned payments =====

    private void Tab_Changed(object? sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { IsChecked: true } || MonthView == null) return;
        var plans = TabPlans.IsChecked == true;
        MonthView.IsVisible = !plans;
        PlansView.IsVisible = plans;
        Reload();
    }

    private void Stopped_Changed(object? sender, RoutedEventArgs e) => Reload();

    private void LoadPlans()
    {
        var plans = Db.Calendar().ListPlanned(StoppedCheck.IsChecked == true);
        PlansGrid.ItemsSource = plans;
        PlansEmpty.IsVisible = plans.Count == 0;
        var active = plans.Where(p => p.IsActive).ToList();
        var monthly = active.Sum(p => p.Repeat switch
        {
            Repeats.Weekly => p.AmountCents * 52 / 12,
            Repeats.Monthly => p.AmountCents,
            Repeats.Yearly => p.AmountCents / 12,
            _ => 0
        });
        PlansSummary.Text = active.Count == 0 ? "" : $"{active.Count} active  ·  about {Money.Currency} {Money.Format(monthly)} a month in repeating payments";
    }

    private async Task EditPlan(long id)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.CalendarEdit, Owner)) return;
        var plan = Db.Calendar().GetPlanned(id);
        if (plan == null) return;
        var win = new PlannedPaymentWindow(plan);
        await win.ShowDialog(Owner);
        if (win.Saved) Reload();
    }

    private async void EditPlan_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is PlannedPayment p) await EditPlan(p.Id);
    }

    private async void PlansGrid_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Control c && c.FindAncestorOfType<Button>(true) != null) return;
        if (PlansGrid.SelectedItem is PlannedPayment p) await EditPlan(p.Id);
    }

    private async void TogglePlan_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.CalendarEdit, Owner)) return;
        if ((sender as Control)?.DataContext is not PlannedPayment p) return;
        if (p.IsActive && !await Dialogs.YesNo(Owner,
                $"Stop the planned payment to {p.PayeeName}? No more reminders will come for it. You can resume it later.",
                "Stop planned payment")) return;
        try
        {
            Db.Calendar().SetPlannedActive(p.Id, !p.IsActive);
            Reload();
        }
        catch (Exception ex) { await Dialogs.Warn(Owner, ex.Message); }
    }
}
