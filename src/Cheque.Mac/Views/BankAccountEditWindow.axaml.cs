using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Core;

namespace Cheque.Mac.Views;

public partial class BankAccountEditWindow : Window
{
    private readonly BankAccount _account;
    private readonly bool _isNew;
    private bool _shown;

    public bool Saved { get; private set; }

    public BankAccountEditWindow() : this(null) { }

    public BankAccountEditWindow(BankAccount? existing)
    {
        InitializeComponent();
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

        Title = HeadingText.Text = _isNew ? "Add bank account" : "Edit bank account";
        BankBox.ItemsSource = BankLibrary.Banks;            // the Sri Lankan banks the program knows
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
            CurrentPanel.IsVisible = true;
            CurrentText.Text = _account.NumberMasked;
            NumberLabel.Text = "Change account number (optional)";
            NumberHint.Text = "Leave empty to keep the current number. Showing or changing the number " +
                              "is recorded in the activity log.";
        }

        Opened += (_, _) => BankBox.Focus();
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void Show_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        if (_shown)
        {
            CurrentText.Text = _account.NumberMasked;
            ShowButton.Content = "Show number";
            _shown = false;
            return;
        }
        try
        {
            CurrentText.Text = Db.BankAccounts().RevealNumber(_account.Id);   // this is written to the activity log
            ShowButton.Content = "Hide";
            _shown = true;
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        _account.BankName = (BankBox.Text ?? "").Trim();
        _account.Branch = BranchBox.Text ?? "";
        _account.AccountName = AccountNameBox.Text ?? "";

        try
        {
            var service = Db.BankAccounts();
            if (_isNew) service.AddAccount(_account, NumberBox.Text ?? "");
            else service.UpdateAccount(_account, NumberBox.Text ?? "");     // empty = keep the old number
            Saved = true;
            Close();
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}
