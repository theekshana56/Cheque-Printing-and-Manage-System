using System;
using System.Windows;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class ChequeBooksWindow : Window
{
    private readonly BankAccount _account;
    private readonly BankAccountService _service;

    public ChequeBooksWindow(BankAccount account, BankAccountService service)
    {
        InitializeComponent();
        _account = account;
        _service = service;

        AccountText.Text = $"{account.BankName} {account.NumberMasked}  \u00B7  {account.AccountName}";
        Loaded += (_, _) => { Reload(); FirstBox.Focus(); };
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) Reload();
    }

    private void Reload()
    {
        try
        {
            var list = _service.ListBooks(_account.Id, InactiveCheck.IsChecked == true);
            BookGrid.ItemsSource = list;
            EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            ShowError("Could not load cheque books: " + ex.Message);
        }
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;

        if (!int.TryParse(FirstBox.Text.Trim(), out var first) ||
            !int.TryParse(LastBox.Text.Trim(), out var last))
        {
            ShowError("Enter the first and last cheque numbers using digits only.");
            return;
        }

        try
        {
            _service.AddBook(_account.Id, first, last);
            FirstBox.Clear();
            LastBox.Clear();
            FirstBox.Focus();
            Reload();
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (((FrameworkElement)sender).DataContext is not ChequeBook book) return;

        if (book.IsActive)
        {
            var answer = MessageBox.Show(
                $"Deactivate the cheque book {book.RangeText}?\n\nIts unused numbers can no longer be used " +
                "for new cheques. Cheques already written are not affected, and you can reactivate it any time.",
                "Deactivate cheque book", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
        }

        try
        {
            _service.SetBookActive(book.Id, !book.IsActive);
            Reload();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }
}