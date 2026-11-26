using System;
using System.Windows;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class ChequeBooksWindow : Window
{
    private readonly BankAccount _account;
    private readonly BankAccountService _service;
    private ChequeBook? _editing;          // the book being changed, or null when adding a new one

    public ChequeBooksWindow(BankAccount account, BankAccountService service)
    {
        InitializeComponent();
        _account = account;
        _service = service;

        AccountText.Text = $"{account.BankName} {account.NumberMasked}  ·  {account.AccountName}";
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

    // ===== Add or save changes =====

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;

        if (!int.TryParse(FirstBox.Text.Trim(), out var first) ||
            !int.TryParse(LastBox.Text.Trim(), out var last))
        {
            ShowError("Enter the first and last cheque numbers using digits only.");
            return;
        }

        int? start = null;
        if (StartBox.Text.Trim().Length > 0)
        {
            if (!int.TryParse(StartBox.Text.Trim(), out var s))
            {
                ShowError("Enter the first leaf to use with digits only, or leave it empty to use the whole book.");
                return;
            }
            start = s;
        }

        try
        {
            if (_editing == null)
            {
                _service.AddBook(_account.Id, first, last, start);
            }
            else
            {
                var ask = MessageBox.Show(
                    $"Save the changes to cheque book {_editing.RangeText}?\n\n" +
                    "Changing cheque numbers is recorded in the activity log and highlighted for the Admin.",
                    "Change cheque book", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (ask != MessageBoxResult.Yes) return;
                _service.UpdateBook(_editing.Id, first, last, start);
            }

            EndEdit();
            Reload();
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }

    // ===== Edit =====

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (((FrameworkElement)sender).DataContext is not ChequeBook book) return;

        _editing = book;
        FirstBox.Text = book.FirstNumber.ToString("D6");
        LastBox.Text = book.LastNumber.ToString("D6");
        StartBox.Text = book.HasEarlierLeaves ? book.StartNumber!.Value.ToString("D6") : "";

        FormTitle.Text = $"Edit cheque book {book.RangeText}";
        FormHint.Text = book.Used == 0
            ? "Correct the numbers, then click Save changes."
            : $"{book.Used} {(book.Used == 1 ? "cheque has" : "cheques have")} been written from this book, " +
              "so the numbers can only change in a way that still includes them.";
        SaveButton.Content = "Save changes";
        CancelEditButton.Visibility = Visibility.Visible;
        FirstBox.Focus();
        FirstBox.SelectAll();
    }

    private void CancelEdit_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        EndEdit();
    }

    private void EndEdit()
    {
        _editing = null;
        FirstBox.Clear();
        LastBox.Clear();
        StartBox.Clear();
        FormTitle.Text = "Add a new cheque book";
        FormHint.Text = "Enter the first and last numbers printed on the cheque book, for example 000101 and 000150.";
        SaveButton.Content = "Add cheque book";
        CancelEditButton.Visibility = Visibility.Collapsed;
        FirstBox.Focus();
    }

    // ===== Delete =====

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (((FrameworkElement)sender).DataContext is not ChequeBook book) return;

        var answer = MessageBox.Show(
            $"Delete the cheque book {book.RangeText}?\n\nUse this only for a book added by mistake. " +
            "No cheques have been written from it. The deletion is recorded in the activity log.",
            "Delete cheque book", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            _service.DeleteBook(book.Id);
            if (_editing?.Id == book.Id) EndEdit();
            Reload();
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not delete: " + ex.Message); }
    }

    // ===== Deactivate / reactivate =====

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
