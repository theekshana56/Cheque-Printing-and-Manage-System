using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cheque.Core;

namespace Cheque.App;

// Find (like QuickBooks): look for cheques by payee, number, date range, amount range, status and bank account
public partial class FindChequesWindow : Window
{
    private sealed record Choice(string Text, long? Id);

    private static readonly string[] Ranges =
        { "Any date", "Today", "This week", "This month", "Last month", "This year", "Choose dates" };

    private static readonly (string Text, string? Status)[] Statuses =
        { ("Any status", null), ("Draft", "DRAFT"), ("Printed", "PRINTED"), ("Void", "VOID") };

    // What the bank did (the database's words: ChequeQuery.BankStatus)
    private static readonly (string Text, string? Status)[] BankStatuses =
        { ("Anything", null), ("Waiting to clear", "WAITING"), ("Cleared", "CLEARED"), ("Cleared (auto) only", "AUTO"), ("Returned", "RETURNED") };

    private bool _settingDates;

    // The cheque chosen to open, or null
    public long? ChosenId { get; private set; }

    // "Quick search (type anything)" was clicked
    public bool QuickSearchRequested { get; private set; }

    public FindChequesWindow(Window owner)
    {
        InitializeComponent();
        Owner = owner;
        DateRangeBox.ItemsSource = Ranges;
        DateRangeBox.SelectedIndex = 0;
        StatusBox.ItemsSource = Statuses.Select(s => s.Text).ToList();
        StatusBox.SelectedIndex = 0;
        BankBox.ItemsSource = new List<Choice> { new("Any account", null) };
        BankBox.SelectedIndex = 0;
        ReasonBox.ItemsSource = new[] { "Any reason" }.Concat(ChequeRules.ReturnReasons.Select(r => r.Text)).ToList();
        ReasonBox.SelectedIndex = 0;
        BankStatusBox.ItemsSource = BankStatuses.Select(s => s.Text).ToList();
        BankStatusBox.SelectedIndex = 0;
        Loaded += async (_, _) =>
        {
            PayeeBox.Focus();
            await LoadChoicesAsync();
        };
    }

    private async Task LoadChoicesAsync()
    {
        try
        {
            var (payees, banks) = await Task.Run(() =>
                (AppDb.Payees().Search(null, true).Select(p => p.Name).ToList(),
                 AppDb.BankAccounts().ListAccounts(true)));
            var text = PayeeBox.Text;
            PayeeBox.ItemsSource = payees;
            PayeeBox.Text = text;
            BankBox.ItemsSource = new[] { new Choice("Any account", null) }
                .Concat(banks.Select(b => new Choice($"{b.BankName} •••• {b.Last4}", b.Id))).ToList();
            BankBox.SelectedIndex = 0;
        }
        catch { /* the boxes can still be typed in */ }
    }

    private string? ChosenBankStatus => BankStatuses[Math.Max(0, BankStatusBox.SelectedIndex)].Status;

    // The bank date and the reason only matter once it is cleared or returned
    private void BankStatus_Changed(object sender, SelectionChangedEventArgs e)
    {
        var s = ChosenBankStatus;
        var dated = s is "CLEARED" or "AUTO" or "RETURNED";
        BankDateLabel.Visibility = BankDatePanel.Visibility = dated ? Visibility.Visible : Visibility.Collapsed;
        ReasonLabel.Visibility = ReasonBox.Visibility = s == "RETURNED" ? Visibility.Visible : Visibility.Collapsed;
        if (!dated) { ClearFromDate.SelectedDate = null; ClearToDate.SelectedDate = null; }
        if (s != "RETURNED") ReasonBox.SelectedIndex = 0;
    }

    // A quick range fills in the two dates
    private void DateRange_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (FromDate == null || ToDate == null) return;
        var today = DateTime.Today;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var month = new DateTime(today.Year, today.Month, 1);
        (DateTime? From, DateTime? To)? range = DateRangeBox.SelectedIndex switch
        {
            0 => (null, null),
            1 => (today, today),
            2 => (monday, monday.AddDays(6)),
            3 => (month, month.AddMonths(1).AddDays(-1)),
            4 => (month.AddMonths(-1), month.AddDays(-1)),
            5 => (new DateTime(today.Year, 1, 1), new DateTime(today.Year, 12, 31)),
            _ => null                                     // "Choose dates": keep what is there
        };
        if (range is not { } r) return;
        _settingDates = true;
        FromDate.SelectedDate = r.From;
        ToDate.SelectedDate = r.To;
        _settingDates = false;
    }

    // Picking a date by hand means "Choose dates"
    private void Date_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_settingDates || DateRangeBox == null) return;
        if (FromDate.SelectedDate != null || ToDate.SelectedDate != null) DateRangeBox.SelectedIndex = Ranges.Length - 1;
    }

    private void ShowMessage(string text, bool error)
    {
        ResultText.Text = text;
        ResultText.Foreground = error
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xB4, 0x23, 0x18))
            : (System.Windows.Media.Brush)FindResource("TextBrush");
    }

    private static bool TryAmount(string text, out long? cents)
    {
        cents = null;
        var t = text.Trim().Replace(",", "");
        if (t.Length == 0) return true;
        if (!Money.TryParseCents(t, out var c)) return false;
        cents = c;
        return true;
    }

    private async void Find_Click(object sender, RoutedEventArgs e)
    {
        if (!TryAmount(AmountFromBox.Text, out var min) || !TryAmount(AmountToBox.Text, out var max))
        {
            ShowMessage("The amount is not a valid number. Type it like 25000 or 25,000.50.", true);
            return;
        }
        if (min > max) (min, max) = (max, min);
        var from = FromDate.SelectedDate;
        var to = ToDate.SelectedDate;
        if (from > to) (from, to) = (to, from);

        var clearFrom = ClearFromDate.SelectedDate;
        var clearTo = ClearToDate.SelectedDate;
        if (clearFrom > clearTo) (clearFrom, clearTo) = (clearTo, clearFrom);

        var query = new ChequeQuery
        {
            Payee = PayeeBox.Text,
            Number = NumberBox.Text,
            Invoice = InvoiceBox.Text,
            BankStatus = ChosenBankStatus,
            ClearFrom = clearFrom,
            ClearTo = clearTo,
            ReturnReason = ReasonBox.SelectedIndex > 0 ? ChequeRules.ReturnReasons[ReasonBox.SelectedIndex - 1].Code : null,
            From = from,
            To = to,
            MinCents = min,
            MaxCents = max,
            Status = Statuses[Math.Max(0, StatusBox.SelectedIndex)].Status,
            BankAccountId = (BankBox.SelectedItem as Choice)?.Id
        };

        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            var found = await Task.Run(() => AppDb.Cheques().Find(query));
            ResultGrid.ItemsSource = found;
            EmptyText.Text = "No cheques match. Try fewer boxes, or a wider date or amount range.";
            EmptyText.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var total = found.Where(c => c.Status != "VOID").Sum(c => c.AmountCents ?? 0);
            var more = found.Count >= query.Limit ? $" (the first {query.Limit}; narrow the search to see the rest)" : "";
            ShowMessage(found.Count == 0 ? "Nothing found."
                : $"{found.Count} cheque{(found.Count == 1 ? "" : "s")} found{more}  ·  total {Money.Currency} {Money.Format(total)} (void cheques not counted)", false);

            if (found.Count > 0)
            {
                ResultGrid.SelectedIndex = 0;
                ResultGrid.Focus();
            }
        }
        catch (Exception ex) { ShowMessage("Could not search: " + ex.Message, true); }
        finally { Mouse.OverrideCursor = null; }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        PayeeBox.Text = "";
        NumberBox.Text = "";
        AmountFromBox.Text = "";
        AmountToBox.Text = "";
        DateRangeBox.SelectedIndex = 0;
        StatusBox.SelectedIndex = 0;
        BankBox.SelectedIndex = 0;
        InvoiceBox.Text = "";
        BankStatusBox.SelectedIndex = 0;
        ResultGrid.ItemsSource = null;
        EmptyText.Text = "Fill in what you know and click Find.";
        EmptyText.Visibility = Visibility.Visible;
        ResultText.Text = "";
        PayeeBox.Focus();
    }

    private void Result_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => OpenButton.IsEnabled = ResultGrid.SelectedItem is ChequeRow;

    private void Result_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ResultGrid.SelectedItem is ChequeRow) Open_Click(sender, e);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (ResultGrid.SelectedItem is not ChequeRow row) return;
        ChosenId = row.Id;
        DialogResult = true;
    }

    private void Quick_Click(object sender, RoutedEventArgs e)
    {
        QuickSearchRequested = true;
        DialogResult = false;
    }
}
