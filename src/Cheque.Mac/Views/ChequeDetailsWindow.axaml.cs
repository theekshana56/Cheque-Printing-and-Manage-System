using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Core;

namespace Cheque.Mac.Views;

// The invoice number, memo and attached files of any cheque, also after it was printed
// (the invoice often arrives later). A void cheque is shown as it was.
public partial class ChequeDetailsWindow : Window
{
    private readonly ChequeRow _cheque;

    public bool Saved { get; private set; }

    public ChequeDetailsWindow() : this(new ChequeRow()) { }

    public ChequeDetailsWindow(ChequeRow cheque)
    {
        InitializeComponent();
        _cheque = cheque;
        SummaryText.Text = $"Cheque No. {cheque.NumberText}  ·  {cheque.PayeeText}  ·  {Money.Currency} {cheque.AmountText}  ·  {cheque.StatusText}";
        Papers.ShowError = ShowError;
        if (cheque.Id != 0) Papers.Load(cheque);
        if (cheque.Status == "VOID")
        {
            SaveButton.IsVisible = false;
            CancelButton.Content = "Close";
        }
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
        if (!Papers.HasChanges(_cheque)) { Close(); return; }
        try
        {
            Papers.Apply(_cheque.Id);
            Saved = true;
            Close();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }
}
