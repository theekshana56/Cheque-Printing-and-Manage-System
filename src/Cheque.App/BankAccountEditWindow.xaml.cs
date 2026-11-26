using System;
using System.Windows;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class BankAccountEditWindow : Window
{
    private readonly BankAccount _account;
    private readonly BankAccountService _service;
    private readonly bool _isNew;
    private bool _shown;

    public BankAccountEditWindow(BankAccount? existing, BankAccountService service)
    {
        InitializeComponent();
        _service = service;
        _isNew = existing == null;

        // Work on a copy so Cancel leaves the list untouched
        _account = existing == null
            ? new BankAccount()
            : new BankAccount
            {
                Id = existing.Id,
                BankName = existing.BankName,
                Branch = existing.Branch,
                AccountName = existing.AccountName,
                Last4 = existing.Last4,
                IsActive = existing.IsActive
            };

        HeadingText.Text = _isNew ? "Add bank account" : "Edit bank account";
        BankBox.ItemsSource = BankLibrary.Banks;           // the Sri Lankan banks the program knows
        BankBox.Text = _account.BankName;
        BranchBox.Text = _account.Branch ?? "";
        AccountNameBox.Text = _account.AccountName;

        if (_isNew)
        {
            NumberLabel.Text = "Account number";
            NumberHint.Text = "Letters and digits only. It is stored encrypted.";
        }
        else
        {
            CurrentLabel.Visibility = Visibility.Visible;
            CurrentRow.Visibility = Visibility.Visible;
            CurrentText.Text = _account.NumberMasked;
            NumberLabel.Text = "Change account number (optional)";
            NumberHint.Text = "Leave empty to keep the current number. Showing or changing the number " +
                              "is recorded in the activity log.";
        }

        Loaded += (_, _) =>
        {
            BankBox.Focus();
            (BankBox.Template.FindName("PART_EditableTextBox", BankBox) as System.Windows.Controls.TextBox)?.SelectAll();
        };
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;

        if (_shown)
        {
            CurrentText.Text = _account.NumberMasked;
            ShowButton.Content = "Show number";
            _shown = false;
            return;
        }

        try
        {
            CurrentText.Text = _service.RevealNumber(_account.Id);   // this is written to the activity log
            ShowButton.Content = "Hide";
            _shown = true;
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;

        _account.BankName = BankBox.Text;
        _account.Branch = BranchBox.Text;
        _account.AccountName = AccountNameBox.Text;

        try
        {
            if (_isNew) _service.AddAccount(_account, NumberBox.Text);
            else _service.UpdateAccount(_account, NumberBox.Text);   // empty = keep the old number
            DialogResult = true;
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}