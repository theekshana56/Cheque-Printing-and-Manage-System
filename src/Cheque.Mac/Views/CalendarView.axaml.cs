using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Cheque.Core;
using CalendarItem = Cheque.Core.CalendarItem;          // Avalonia has a CalendarItem of its own

namespace Cheque.Mac.Views;

// The payment calendar (the same as Windows): a month of cheques and planned payments, coloured by days left,
// the chosen day's list, and the planned payments themselves
public partial class CalendarView : UserControl
{
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _selected = DateTime.Today;
    private DateTime _firstCell;
    private List<CalendarItem> _items = new();

    public CalendarView() : this(null) { }

    public CalendarView(DateTime? day)
    {
        InitializeComponent();
        if (day is DateTime d)
        {
            _selected = d.Date;
            _month = new DateTime(d.Year, d.Month, 1);
        }
        foreach (var name in new[] { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" })
            DayNames.Children.Add(new TextBlock { Text = name, FontSize = 11, FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 0, 0, 4),
                                                  Foreground = Brush.Parse("#667085") });
        BuildColourKey();
        AttachedToVisualTree += (_, _) => Reload();
    }

    private Window Owner => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("No window.");

    private void BuildColourKey()
    {
        var shades = DueColors.Key.Select(k => (DueColors.For(k.Days).Fill, k.Label))
            .Append((DueColors.Paid.Strip, "✓ Printed")).Append((DueColors.Voided.Strip, "✕ Void")).ToList();
        for (var i = 0; i < shades.Count; i++)
        {
            KeyStrip.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            KeyLabels.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var strip = new Border { Background = DueColors.Brush(shades[i].Item1), Margin = new Thickness(0, 0, 1, 0) };
            Grid.SetColumn(strip, i);
            KeyStrip.Children.Add(strip);
            var label = new TextBlock { Text = shades[i].Item2, FontSize = 10, Foreground = Brush.Parse("#667085") };
            Grid.SetColumn(label, i);
            KeyLabels.Children.Add(label);
        }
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
        _firstCell = _month.AddDays(-(((int)_month.DayOfWeek + 6) % 7));       // the Monday on or before the 1st
        _items = Db.Calendar().Items(_firstCell, _firstCell.AddDays(41));

        MonthText.Text = _month.ToString("MMMM yyyy", En);
        var inMonth = _items.Where(i => i.Date.Month == _month.Month && i.Date.Year == _month.Year).ToList();
        long Sum(params string[] kinds) => inMonth.Where(i => kinds.Contains(i.Kind)).Sum(i => i.AmountCents);
        var parts = new List<string>();
        if (Sum(CalendarItem.Printed) > 0) parts.Add($"{Money.Currency} {Money.Format(Sum(CalendarItem.Printed))} in printed cheques");
        if (Sum(CalendarItem.Draft) > 0) parts.Add($"{Money.Format(Sum(CalendarItem.Draft))} not printed yet");
        if (Sum(CalendarItem.Planned, CalendarItem.Overdue) > 0) parts.Add($"{Money.Format(Sum(CalendarItem.Planned, CalendarItem.Overdue))} planned");
        var voids = inMonth.Count(i => i.IsVoid);
        if (voids > 0) parts.Add($"{voids} void");
        MonthTotalText.Text = parts.Count == 0 ? "Nothing is due this month." : string.Join("  ·  ", parts);
        Render();
    }

    private void Render()
    {
        var lastDay = _month.AddMonths(1).AddDays(-1);
        var weeks = (int)Math.Ceiling(((lastDay - _firstCell).Days + 1) / 7.0);
        DaysGrid.Rows = weeks;
        DaysGrid.Children.Clear();
        for (var i = 0; i < weeks * 7; i++)
        {
            var day = _firstCell.AddDays(i);
            DaysGrid.Children.Add(Cell(day, _items.Where(x => x.Date == day).ToList()));
        }
        ShowDay(_selected);
    }

    private Border Cell(DateTime day, List<CalendarItem> items)
    {
        var inMonth = day.Month == _month.Month;
        var isToday = day == DateTime.Today;
        var isSelected = day == _selected;

        var number = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(11),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = isToday ? Brush.Parse("#0F4C81") : Brushes.Transparent,
            Child = new TextBlock
            {
                Text = day.Day.ToString(En), FontSize = 12,
                FontWeight = isToday ? FontWeight.Bold : FontWeight.Normal,
                Foreground = isToday ? Brushes.White : Brush.Parse(inMonth ? "#1D2939" : "#98A2B3"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        var top = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(number, Dock.Left);
        top.Children.Add(number);

        var paying = items.Where(x => !x.IsVoid).ToList();
        if (paying.Count > 0)
        {
            var total = new TextBlock
            {
                Text = (paying.Sum(x => x.AmountCents) / 100m).ToString("N0", En), FontSize = 10, FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, Foreground = Brush.Parse("#475467")
            };
            DockPanel.SetDock(total, Dock.Right);
            top.Children.Add(total);
        }

        var stack = new StackPanel();
        stack.Children.Add(top);

        // The most urgent unpaid payment gets a chip coloured by days left
        var waiting = items.Where(x => x.NeedsAction).OrderBy(x => x.DaysLeft).ToList();
        if (waiting.Count > 0)
        {
            var urgent = waiting[0];
            stack.Children.Add(Chip(DueColors.For(urgent),
                (urgent.IsLate ? "⚠ " : "") + urgent.DaysText + (waiting.Count > 1 ? $" +{waiting.Count - 1}" : "")));
        }
        var printed = items.Count(x => x.Kind == CalendarItem.Printed);
        var voids = items.Count(x => x.IsVoid);
        if (printed > 0) stack.Children.Add(Chip(DueColors.Paid, $"✓ {printed} printed"));
        if (voids > 0) stack.Children.Add(Chip(DueColors.Voided, $"✕ {voids} void"));

        var cell = new Border
        {
            Margin = new Thickness(2), Padding = new Thickness(5, 4), CornerRadius = new CornerRadius(8), MinHeight = 74,
            Cursor = new Cursor(StandardCursorType.Hand),
            BorderThickness = new Thickness(isSelected ? 1.5 : 1),
            BorderBrush = Brush.Parse(isSelected ? "#0F4C81" : "#EAECF0"),
            Background = Brush.Parse(isSelected ? "#E8F1FA" : inMonth ? "#FFFFFF" : "#F9FAFB"),
            Child = stack
        };
        if (items.Count > 0)
            ToolTip.SetTip(cell, string.Join("\n", items.Select(x => $"{x.PayeeName}  {x.AmountText}  ({x.DaysText})")));
        cell.PointerReleased += (_, _) => SelectDay(day);
        return cell;
    }

    private static Border Chip(DueColors.Shade shade, string text) => new()
    {
        Background = DueColors.Brush(shade.Fill), CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 0, 4, 1),
        Margin = new Thickness(0, 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
        Child = new TextBlock
        {
            Text = text, FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = DueColors.Brush(shade.Text),
            TextTrimming = TextTrimming.CharacterEllipsis
        }
    };

    private void SelectDay(DateTime day)
    {
        _selected = day;
        if (day.Month != _month.Month || day.Year != _month.Year)
        {
            _month = new DateTime(day.Year, day.Month, 1);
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
        _selected = _month.Month == DateTime.Today.Month && _month.Year == DateTime.Today.Year ? DateTime.Today : _month;
        Reload();
    }

    private void Today_Click(object? sender, RoutedEventArgs e)
    {
        _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _selected = DateTime.Today;
        Reload();
    }

    // ===== Acting on a planned payment =====

    private async void WriteFor_Click(object? sender, RoutedEventArgs e)
    {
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
        var win = new PlannedPaymentWindow(null, _selected < DateTime.Today ? DateTime.Today : _selected);
        await win.ShowDialog(Owner);
        if (win.Saved) Reload();
    }

    private async void Add_Click(object? sender, RoutedEventArgs e)
    {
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
