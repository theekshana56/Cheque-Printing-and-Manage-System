using System;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;

namespace Cheque.App;

public partial class BankAccountsPage : UserControl
{
    public BankAccountsPage() { InitializeComponent(); }

    private void Page_Loaded(object sender, RoutedEventArgs e) => Reload();

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) Reload();
    }

    private void Reload()
    {
        try
        {
            var list = AppDb.BankAccounts().ListAccounts(InactiveCheck.IsChecked == true);
            AccountGrid.ItemsSource = list;
            CountText.Text = list.Count == 1 ? "1 account" : $"{list.Count} accounts";

            EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = "No bank accounts yet. Click “Add bank account” to create the first one.";
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not load bank accounts: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Layout_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.BankLayout, this)) return;
        if (((FrameworkElement)sender).DataContext is not BankAccount a) return;
        var win = new TemplateDesignerWindow(a) { Owner = Window.GetWindow(this) };
        win.ShowDialog();
    }

    private void OpenEdit(BankAccount? account)
    {
        if (!Perms.Check(Permissions.BankEdit, this)) return;
        var win = new BankAccountEditWindow(account, AppDb.BankAccounts()) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) Reload();
    }

    private void Add_Click(object sender, RoutedEventArgs e) => OpenEdit(null);

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is BankAccount a) OpenEdit(a);
    }

    private void Grid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (AccountGrid.SelectedItem is BankAccount a &&
            e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase)
            OpenEdit(a);
    }

    private void Books_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.BankEdit, this)) return;
        if (((FrameworkElement)sender).DataContext is not BankAccount a) return;
        var win = new ChequeBooksWindow(a, AppDb.BankAccounts()) { Owner = Window.GetWindow(this) };
        win.ShowDialog();
    }

    // Only the Admin sees "Delete"
    private void AdminOnly_Loaded(object sender, RoutedEventArgs e)
        => ((FrameworkElement)sender).Visibility = Session.Role == "admin" ? Visibility.Visible : Visibility.Collapsed;

    // A bank account can be deleted only when no cheque was ever written on it. If cheques exist they are
    // permanent, so the account is deactivated instead.
    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not BankAccount a) return;
        const string title = "Delete bank account";

        if (MessageBox.Show(
                $"Delete “{a.BankName} {a.NumberMasked}” for good?\n\n" +
                "This is only possible when no cheque has ever been written on it. Its empty cheque books, " +
                "print layout and any planned payments on it will be removed too. The activity log keeps a record " +
                "that it was deleted. This cannot be undone.",
                title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        try
        {
            AppDb.BankAccounts().DeleteAccount(a.Id);
            Reload();
        }
        catch (InvalidOperationException ex)
        {
            // Cheques on record (permanent): offer to deactivate instead
            if (a.IsActive && MessageBox.Show(ex.Message + "\n\nDeactivate the account instead?",
                    title, MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                try { AppDb.BankAccounts().SetAccountActive(a.Id, false); Reload(); }
                catch (Exception ex2) { MessageBox.Show(ex2.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning); }
            }
            else MessageBox.Show(ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.BankEdit, this)) return;
        if (((FrameworkElement)sender).DataContext is not BankAccount a) return;

        if (a.IsActive)
        {
            var answer = MessageBox.Show(
                $"Deactivate “{a.BankName} {a.NumberMasked}”?\n\nYou will not be able to add cheque books or " +
                "write new cheques on it. Existing cheques are not affected, and you can reactivate it any time.",
                "Deactivate bank account", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
        }

        try
        {
            AppDb.BankAccounts().SetAccountActive(a.Id, !a.IsActive);
            Reload();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}