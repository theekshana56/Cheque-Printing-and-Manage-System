using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Core;

namespace Cheque.Mac.Views;

// The Admin records what the bank did with printed cheques, from the bank statement (the same as on Windows):
// cleared (paid: the money left the account) for one or several cheques, or returned (sent back unpaid) for one
public partial class BankStatusWindow : Window
{
    private readonly bool _returned;
    private readonly List<ChequeRow> _cheques;

    public bool Done { get; private set; }

    public BankStatusWindow() : this(Array.Empty<ChequeRow>(), false) { }

    public BankStatusWindow(IEnumerable<ChequeRow> cheques, bool returned)
    {
        InitializeComponent();
        _returned = returned;
        _cheques = cheques.ToList();
        ChequeList.ItemsSource = _cheques;

        var total = _cheques.Sum(c => c.AmountCents ?? 0);
        var count = _cheques.Count == 1 ? "1 cheque" : $"{_cheques.Count} cheques";
        if (returned)
        {
            Title = HeadingText.Text = "Cheque returned";
            SummaryText.Text = "The bank sent this cheque back unpaid (a cheque return notice). It stays in the list as Returned " +
                               "so it is not forgotten: you can then void it and write a new cheque for the payee.";
            DateLabel.Text = "Date it was returned";
            ReasonPanel.IsVisible = true;
            ReasonCombo.ItemsSource = ChequeRules.ReturnReasons;
            ReasonCombo.SelectedIndex = 0;
            NoteLabel.Text = "Note (needed when the reason is \"Other\")";
            ConfirmButton.Content = "Mark returned";
        }
        else
        {
            Title = HeadingText.Text = "Mark cleared";
            SummaryText.Text = $"{count}  ·  {Money.Currency} {Money.Format(total)}. The bank statement shows the money " +
                               "has left the account.";
            DateLabel.Text = "Date on the bank statement";
            ConfirmButton.Content = _cheques.Count == 1 ? "Mark cleared" : $"Mark {_cheques.Count} cleared";
        }
        DatePick.SelectedDate = DateTime.Today;
        DatePick.DisplayDateEnd = DateTime.Today;
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Confirm_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        if (DatePick.SelectedDate is not DateTime date) { ShowError("Choose the date."); return; }
        try
        {
            var cheques = Db.Cheques();
            if (_returned)
            {
                if (ReasonCombo.SelectedItem is not VoidReason reason) { ShowError("Choose why it was returned."); return; }
                cheques.MarkReturned(_cheques[0].Id, date, reason.Code, NoteBox.Text);
            }
            else cheques.MarkCleared(_cheques.Select(c => c.Id), date, NoteBox.Text);
            Done = true;
            Close();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }
}
