using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class PlannedPaymentWindow : Window
{
    private static readonly int[] RemindChoices = { 0, 1, 2, 3, 5, 7, 14 };

    private readonly PlannedPayment? _existing;
    private List<Payee> _payees = new();

    public PlannedPaymentWindow(PlannedPayment? existing, DateTime? date = null)
    {
        InitializeComponent();
        _existing = existing;
        LoadPayees(null);

        foreach (var r in Repeats.All)
            RepeatCombo.Items.Add(new ComboBoxItem { Content = Repeats.Label(r), Tag = r });
        foreach (var d in RemindChoices)
            RemindCombo.Items.Add(new ComboBoxItem
            {
                Content = d == 0 ? "On the day" : d == 1 ? "1 day before" : $"{d} days before",
                Tag = d
            });

        AccountCombo.Items.Add(new ComboBoxItem { Content = "Any account", Tag = null });
        foreach (var a in AppDb.BankAccounts().ListAccounts(false))
            AccountCombo.Items.Add(new ComboBoxItem { Content = $"{a.BankName} •••• {a.Last4}", Tag = a.Id });

        if (existing == null)
        {
            HeadingText.Text = "Add planned payment";
            DatePick.SelectedDate = date ?? DateTime.Today.AddDays(7);
            Select(RepeatCombo, Repeats.Monthly);
            Select(RemindCombo, 3);
            AccountCombo.SelectedIndex = AccountCombo.Items.Count == 2 ? 1 : 0;   // only one account: use it
        }
        else
        {
            HeadingText.Text = "Edit planned payment";
            PayeeCombo.SelectedItem = _payees.FirstOrDefault(p => p.Id == existing.PayeeId);
            AmountBox.Text = (existing.AmountCents / 100m).ToString("0.00", CultureInfo.InvariantCulture);
            DatePick.SelectedDate = CalendarRules.ParseDay(existing.FirstDate);
            EndPick.SelectedDate = CalendarRules.ParseDay(existing.EndDate);
            Select(RepeatCombo, existing.Repeat);
            Select(RemindCombo, existing.RemindDays);
            if (existing.BankAccountId is long id && !Select(AccountCombo, id))
                AccountCombo.Items.Add(new ComboBoxItem { Content = existing.BankText + " (deactivated)", Tag = id, IsSelected = true });
            else if (existing.BankAccountId == null) AccountCombo.SelectedIndex = 0;
            NoteBox.Text = existing.Note ?? "";
        }

        Repeat_Changed(this, null!);
        Loaded += (_, _) => PayeeCombo.Focus();
    }

    private static bool Select(ComboBox box, object value)
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, value));
        if (item == null) return false;
        box.SelectedItem = item;
        return true;
    }

    private void LoadPayees(HashSet<long>? before)
    {
        _payees = AppDb.Payees().Search("", true)
                       .Where(p => p.IsActive || p.Id == _existing?.PayeeId)
                       .ToList();
        PayeeCombo.ItemsSource = _payees;
        if (before != null)
            PayeeCombo.SelectedItem = _payees.FirstOrDefault(p => !before.Contains(p.Id));
    }

    private void NewPayee_Click(object sender, RoutedEventArgs e)
    {
        var before = _payees.Select(p => p.Id).ToHashSet();
        var win = new PayeeEditWindow(null, AppDb.Payees()) { Owner = this };
        if (win.ShowDialog() == true) LoadPayees(before);
    }

    private string Repeat() => (RepeatCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? Repeats.Once;

    private void Repeat_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (EndPanel == null) return;
        var once = Repeat() == Repeats.Once;
        EndPanel.Visibility = once ? Visibility.Hidden : Visibility.Visible;
        DateLabel.Text = once ? "Due date" : "First due date";
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;

        if (PayeeCombo.SelectedItem is not Payee payee)
        {
            ShowError("Choose the payee from the list. If they are not there, click “+ New payee”.");
            return;
        }
        if (!Money.TryParseCents(AmountBox.Text, out var cents))
        {
            ShowError("Enter a valid amount greater than zero, for example 25,000.00.");
            return;
        }
        if (DatePick.SelectedDate is not DateTime date)
        {
            ShowError("Choose the due date.");
            return;
        }

        var plan = new PlannedPayment
        {
            Id = _existing?.Id ?? 0,
            PayeeId = payee.Id,
            AmountCents = cents,
            BankAccountId = (AccountCombo.SelectedItem as ComboBoxItem)?.Tag as long?,
            FirstDate = CalendarRules.Day(date),
            Repeat = Repeat(),
            EndDate = EndPick.SelectedDate is DateTime end && Repeat() != Repeats.Once ? CalendarRules.Day(end) : null,
            RemindDays = (RemindCombo.SelectedItem as ComboBoxItem)?.Tag as int? ?? 3,
            Note = NoteBox.Text
        };

        try
        {
            var service = AppDb.Calendar();
            if (_existing == null) service.AddPlanned(plan);
            else service.UpdatePlanned(plan);
            Reminders.CheckSoon();
            DialogResult = true;
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}
