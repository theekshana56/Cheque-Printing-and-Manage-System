using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cheque.Core;

namespace Cheque.Mac.Views;

public partial class BankAccountsView : UserControl
{
    public BankAccountsView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Reload();
    }

    private Window Owner => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("No window.");

    private void Filter_Changed(object? sender, RoutedEventArgs e) => Reload();

    private async void Reload()
    {
        try
        {
            var list = Db.BankAccounts().ListAccounts(InactiveCheck.IsChecked == true);
            AccountGrid.ItemsSource = list;
            EmptyText.IsVisible = list.Count == 0;
        }
        catch (Exception ex)
        {
            if (TopLevel.GetTopLevel(this) is Window w) await Dialogs.Warn(w, "Could not load bank accounts: " + ex.Message);
        }
    }

    private async Task OpenEdit(BankAccount? account)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.BankEdit, Owner)) return;
        var win = new BankAccountEditWindow(account);
        await win.ShowDialog(Owner);
        if (win.Saved) Reload();
    }

    private async void Add_Click(object? sender, RoutedEventArgs e) => await OpenEdit(null);

    private async void Edit_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is BankAccount a) await OpenEdit(a);
    }

    private async void Grid_DoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (e.Source is Control c && c.FindAncestorOfType<Button>(true) != null) return;
        if (AccountGrid.SelectedItem is BankAccount a) await OpenEdit(a);
    }

    private async void Books_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.BankEdit, Owner)) return;
        if ((sender as Control)?.DataContext is not BankAccount a) return;
        await new ChequeBooksWindow(a).ShowDialog(Owner);
    }

    // Where each field prints on this account's cheques
    private async void Layout_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.BankLayout, Owner)) return;
        if ((sender as Control)?.DataContext is not BankAccount a) return;
        await new LayoutWindow(a).ShowDialog(Owner);
    }

    private async void Toggle_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.BankEdit, Owner)) return;
        if ((sender as Control)?.DataContext is not BankAccount a) return;
        if (a.IsActive && !await Dialogs.YesNo(Owner,
                $"Deactivate \"{a.BankName} {a.NumberMasked}\"?\n\nYou will not be able to add cheque books or " +
                "write new cheques on it. Existing cheques are not affected, and you can reactivate it any time.",
                "Deactivate bank account")) return;
        try
        {
            Db.BankAccounts().SetAccountActive(a.Id, !a.IsActive);
            Reload();
        }
        catch (Exception ex) { await Dialogs.Warn(Owner, ex.Message); }
    }
}
