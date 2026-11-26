using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class CalendarPage : UserControl
{
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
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
            _month = new DateTime(d.Year, d.Month, 1);
        }
    }

    private MainWindow? Main => Window.GetWindow(this) as MainWindow;

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (DayNames.Children.Count == 0)
            foreach (var name in new[] { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" })
                DayNames.Children.Add(new TextBlock
                {
                    Text = name,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextMutedBrush"),
                    Margin = new Thickness(8, 0, 0, 0)
                });
        if (KeyStrip.Children.Count == 0) BuildColourKey();
        Reload();
    }

    // The colour strip and its labels under the calendar
    private void BuildColourKey()
    {
        foreach (var (days, label) in DueColors.Key)
        {
            KeyStrip.Children.Add(new Border { Background = DueColors.Brush(DueColors.For(days).Fill), Margin = new Thickness(0, 0, 1, 0) });
            KeyLabels.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = (Brush)FindResource("TextMutedBrush") });
        }
        foreach (var (shade, label) in new[] { (DueColors.Paid, "\u2713 Printed"), (DueColors.Voided, "\u2715 Void") })
        {
            KeyStrip.Children.Add(new Border { Background = DueColors.Brush(shade.Strip), Margin = new Thickness(0, 0, 1, 0) });
            KeyLabels.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = (Brush)FindResource("TextMutedBrush") });
        }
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

    // ===== Month view =====

    private void LoadMonth()
    {
        // Six weeks from the Monday on or before the 1st
        _firstCell = _month.AddDays(-(((int)_month.DayOfWeek + 6) % 7));
        _items = AppDb.Calendar().Items(_firstCell, _firstCell.AddDays(41));

        MonthText.Text = _month.ToString("MMMM yyyy", En);
        var inMonth = _items.Where(i => i.Date.Month == _month.Month && i.Date.Year == _month.Year).ToList();
        long Sum(params string[] kinds) => inMonth.Where(i => kinds.Contains(i.Kind)).Sum(i => i.AmountCents);
        var parts = new List<string>();
        if (Sum(CalendarItem.Printed) > 0) parts.Add($"{Money.Currency} {Money.Format(Sum(CalendarItem.Printed))} in printed cheques");
        if (Sum(CalendarItem.Draft) > 0) parts.Add($"{Money.Format(Sum(CalendarItem.Draft))} not printed yet");
        if (Sum(CalendarItem.Planned, CalendarItem.Overdue) > 0)
            parts.Add($"{Money.Format(Sum(CalendarItem.Planned, CalendarItem.Overdue))} planned");
        var voids = inMonth.Count(i => i.IsVoid);
        if (voids > 0) parts.Add($"{voids} void");
        MonthTotalText.Text = parts.Count == 0 ? "Nothing is due this month." : string.Join("  ·  ", parts);

        Render();
    }

    private const double DayHeight = 92;   // the smallest a day square gets, so its text always fits

    private void Render()
    {
        // Only the weeks this month needs (usually 5), so each square gets more room
        var lastDay = _month.AddMonths(1).AddDays(-1);
        var weeks = (int)Math.Ceiling(((lastDay - _firstCell).Days + 1) / 7.0);
        DaysGrid.Rows = weeks;
        DaysGrid.MinHeight = weeks * DayHeight;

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

        var number = new TextBlock
        {
            Text = day.Day.ToString(En),
            FontSize = 13,
            FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
            Foreground = isToday ? Brushes.White
                       : inMonth ? (Brush)FindResource("TextBrush")
                       : (Brush)FindResource("TextMutedBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var numberHolder = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = isToday ? (Brush)FindResource("AccentBrush") : Brushes.Transparent,
            Child = number
        };

        // Top line: the day number on the left, the day's total on the right
        var top = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(numberHolder, Dock.Left);
        top.Children.Add(numberHolder);

        var stack = new StackPanel();
        stack.Children.Add(top);

        // The most urgent unpaid payment gets its own chip (coloured by days left)
        var waiting = items.Where(x => x.NeedsAction).OrderBy(x => x.DaysLeft).ToList();
        if (waiting.Count > 0)
        {
            var urgent = waiting[0];
            stack.Children.Add(Chip(DueColors.For(urgent),
                (urgent.IsLate ? "\u26A0 " : "") + urgent.DaysText + (waiting.Count > 1 ? $"  +{waiting.Count - 1}" : ""),
                new Thickness(0, 6, 0, 0)));
        }

        // Then how many cheques were printed (green) and voided (grey) that day
        var printed = items.Count(x => x.Kind == CalendarItem.Printed);
        var voids = items.Count(x => x.IsVoid);
        if (printed > 0 || voids > 0)
        {
            var counts = new WrapPanel();
            if (printed > 0) counts.Children.Add(Chip(DueColors.Paid, $"\u2713 {printed} printed", new Thickness(0, 4, 4, 0)));
            if (voids > 0) counts.Children.Add(Chip(DueColors.Voided, $"\u2715 {voids} void", new Thickness(0, 4, 0, 0)));
            stack.Children.Add(counts);
        }

        var paying = items.Where(x => !x.IsVoid).ToList();
        if (paying.Count > 0)
        {
            var total = new TextBlock
            {
                Text = (paying.Sum(x => x.AmountCents) / 100m).ToString("N0", En),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("TextSecondaryBrush")
            };
            DockPanel.SetDock(total, Dock.Right);
            top.Children.Add(total);
        }

        var cell = new Border
        {
            Margin = new Thickness(2),
            Padding = new Thickness(6, 5, 6, 5),
            CornerRadius = new CornerRadius(8),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(isSelected ? 1.5 : 1),
            BorderBrush = isSelected ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("LineSoftBrush"),
            Background = isSelected ? (Brush)FindResource("AccentSoftBrush")
                       : inMonth ? Brushes.White
                       : new SolidColorBrush(Color.FromRgb(0xF9, 0xFA, 0xFB)),
            Child = stack,
            ToolTip = items.Count == 0 ? null : string.Join("\n", items.Select(x => $"{x.PayeeName}  {x.AmountText}  ({x.DaysText})"))
        };
        cell.MouseLeftButtonUp += (_, _) => SelectDay(day);
        AutomationPropertiesHelper(cell, day, items.Count);
        return cell;
    }

    private static Border Chip(DueColors.Shade shade, string text, Thickness margin) => new()
    {
        Background = DueColors.Brush(shade.Fill),
        CornerRadius = new CornerRadius(5),
        Padding = new Thickness(5, 1, 5, 2),
        Margin = margin,
        Child = new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = DueColors.Brush(shade.Text),
            TextTrimming = TextTrimming.CharacterEllipsis
        }
    };

    private static void AutomationPropertiesHelper(UIElement cell, DateTime day, int count)
        => System.Windows.Automation.AutomationProperties.SetName(cell,
               day.ToString("d MMMM", En) + (count == 0 ? "" : $", {count} due"));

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
        // e.g. "1 due · 2 printed · 1 void · LKR 12,345.00"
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
        // Due first, then printed, then void
        items = items.OrderBy(i => i.IsVoid ? 2 : i.NeedsAction ? 0 : 1).ToList();
        DayList.ItemsSource = items;
        DayEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => MoveMonth(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => MoveMonth(1);

    private void MoveMonth(int by)
    {
        _month = _month.AddMonths(by);
        _selected = _month.Month == DateTime.Today.Month && _month.Year == DateTime.Today.Year ? DateTime.Today : _month;
        Reload();
    }

    private void Today_Click(object sender, RoutedEventArgs e)
    {
        _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _selected = DateTime.Today;
        Reload();
    }

    // ===== Acting on a planned payment =====

    private void WriteFor_Click(object sender, RoutedEventArgs e)
    {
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
        var win = new PlannedPaymentWindow(null, _selected < DateTime.Today ? DateTime.Today : _selected)
        { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) Reload();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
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
