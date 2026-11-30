using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Core;

namespace Cheque.Mac.Views;

public partial class PlannedPaymentWindow : Window
{
    private static readonly int[] RemindChoices = { 0, 1, 2, 3, 5, 7, 14 };

    private readonly PlannedPayment? _existing;
    private List<Payee> _payees = new();
    private readonly List<long?> _accountIds = new();

    public bool Saved { get; private set; }

    public PlannedPaymentWindow() : this(null) { }

    public PlannedPaymentWindow(PlannedPayment? existing, DateTime? date = null)
    {
        InitializeComponent();
        _existing = existing;
        PayeeBox.ValueMemberBinding = new Avalonia.Data.Binding(nameof(Payee.Name));
        PayeeBox.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Payee>((p, _) => new TextBlock { Text = p?.Name });
        LoadPayees(null);

        RepeatCombo.ItemsSource = Repeats.All.Select(Repeats.Label).ToList();
        RemindCombo.ItemsSource = RemindChoices.Select(d => d == 0 ? "On the day" : d == 1 ? "1 day before" : $"{d} days before").ToList();

        var accounts = new List<string> { "Any account" };
        _accountIds.Add(null);
        foreach (var a in Db.BankAccounts().ListAccounts(false))
        {
            accounts.Add($"{a.BankName} •••• {a.Last4}");
            _accountIds.Add(a.Id);
        }
        if (existing?.BankAccountId is long gone && !_accountIds.Contains(gone))
        {
            accounts.Add(existing.BankText + " (deactivated)");
            _accountIds.Add(gone);
        }
        AccountCombo.ItemsSource = accounts;

        if (existing == null)
        {
            Title = HeadingText.Text = "Add planned payment";
            DatePick.SelectedDate = date ?? DateTime.Today.AddDays(7);
            RepeatCombo.SelectedIndex = Array.IndexOf(Repeats.All, Repeats.Monthly);
            RemindCombo.SelectedIndex = Array.IndexOf(RemindChoices, 3);
            AccountCombo.SelectedIndex = accounts.Count == 2 ? 1 : 0;          // only one account: use it
        }
        else
        {
            Title = HeadingText.Text = "Edit planned payment";
            PayeeBox.SelectedItem = _payees.FirstOrDefault(p => p.Id == existing.PayeeId);
            AmountBox.Text = (existing.AmountCents / 100m).ToString("0.00", CultureInfo.InvariantCulture);
            DatePick.SelectedDate = CalendarRules.ParseDay(existing.FirstDate);
            EndPick.SelectedDate = CalendarRules.ParseDay(existing.EndDate);
            RepeatCombo.SelectedIndex = Math.Max(0, Array.IndexOf(Repeats.All, existing.Repeat));
            RemindCombo.SelectedIndex = Math.Max(0, Array.IndexOf(RemindChoices, existing.RemindDays));
            AccountCombo.SelectedIndex = Math.Max(0, _accountIds.IndexOf(existing.BankAccountId));
            NoteBox.Text = existing.Note ?? "";
        }
        UpdateRepeat();
        Opened += (_, _) => PayeeBox.Focus();
    }

    private void LoadPayees(HashSet<long>? before)
    {
        _payees = Db.Payees().Search("", true).Where(p => p.IsActive || p.Id == _existing?.PayeeId).ToList();
        PayeeBox.ItemsSource = _payees;
        if (before != null) PayeeBox.SelectedItem = _payees.FirstOrDefault(p => !before.Contains(p.Id));
    }

    private Payee? ChosenPayee()
        => PayeeBox.SelectedItem as Payee
           ?? _payees.FirstOrDefault(p => string.Equals(p.Name, (PayeeBox.Text ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    private async void NewPayee_Click(object? sender, RoutedEventArgs e)
    {
        var before = _payees.Select(p => p.Id).ToHashSet();
        var win = new PayeeEditWindow(null);
        await win.ShowDialog(this);
        if (win.Saved) LoadPayees(before);
    }

    private string Repeat() => RepeatCombo.SelectedIndex >= 0 ? Repeats.All[RepeatCombo.SelectedIndex] : Repeats.Once;

    private void Repeat_Changed(object? sender, SelectionChangedEventArgs e) => UpdateRepeat();

    private void UpdateRepeat()
    {
        var once = Repeat() == Repeats.Once;
        EndPanel.IsVisible = !once;
        DateLabel.Text = once ? "Due date" : "First due date";
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        if (ChosenPayee() is not Payee payee) { ShowError("Choose the payee from the list. If they are not there, click \"+ New payee\"."); return; }
        if (!Money.TryParseCents(AmountBox.Text, out var cents)) { ShowError("Enter a valid amount greater than zero, for example 25,000.00."); return; }
        if (DatePick.SelectedDate is not DateTime date) { ShowError("Choose the due date."); return; }

        var plan = new PlannedPayment
        {
            Id = _existing?.Id ?? 0,
            PayeeId = payee.Id,
            AmountCents = cents,
            BankAccountId = AccountCombo.SelectedIndex >= 0 ? _accountIds[AccountCombo.SelectedIndex] : null,
            FirstDate = CalendarRules.Day(date),
            Repeat = Repeat(),
            EndDate = EndPick.SelectedDate is DateTime end && Repeat() != Repeats.Once ? CalendarRules.Day(end) : null,
            RemindDays = RemindCombo.SelectedIndex >= 0 ? RemindChoices[RemindCombo.SelectedIndex] : 3,
            Note = NoteBox.Text
        };
        try
        {
            var service = Db.Calendar();
            if (_existing == null) service.AddPlanned(plan);
            else service.UpdatePlanned(plan);
            Reminders.CheckSoon();
            Saved = true;
            Close();
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}
