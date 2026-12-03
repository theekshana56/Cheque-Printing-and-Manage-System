using System;
using System.Windows;
using Cheque.Core;

namespace Cheque.App;

// The invoice number, memo and attached files of any cheque, also after it was printed
// (the invoice often arrives later). A void cheque is shown as it was.
public partial class ChequeDetailsWindow : Window
{
    private readonly ChequeRow _cheque;

    public ChequeDetailsWindow(ChequeRow cheque)
    {
        InitializeComponent();
        _cheque = cheque;
        SummaryText.Text = $"Cheque No. {cheque.NumberText}  ·  {cheque.PayeeText}  ·  {Money.Currency} {cheque.AmountText}  ·  " +
                           $"{cheque.StatusText}";
        Papers.ShowError = ShowError;
        Papers.Load(cheque);
        if (cheque.Status == "VOID")
        {
            SaveButton.Visibility = Visibility.Collapsed;
            CancelButton.Content = "Close";
        }
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (!Papers.HasChanges(_cheque)) { DialogResult = false; return; }
        try
        {
            Papers.Apply(_cheque.Id);
            DialogResult = true;
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }
}
