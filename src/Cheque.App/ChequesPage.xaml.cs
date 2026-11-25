using System;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;

namespace Cheque.App;

public partial class ChequesPage : UserControl
{
    public ChequesPage() { InitializeComponent(); }

    private void Page_Loaded(object sender, RoutedEventArgs e) => Reload();

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) Reload();
    }

    private string? SelectedStatus()
    {
        if (ChipDraft.IsChecked == true) return "DRAFT";
        if (ChipPrinted.IsChecked == true) return "PRINTED";
        if (ChipVoid.IsChecked == true) return "VOID";
        return null;
    }

    private void Reload()
    {
        try
        {
            var list = AppDb.Cheques().List(SearchBox.Text, SelectedStatus());
            ChequeGrid.ItemsSource = list;

            EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = (SearchBox.Text.Trim().Length > 0 || SelectedStatus() != null)
                ? "No cheques match your filters."
                : "No cheques yet. Click “Write cheque” to write the first one.";
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not load cheques: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenEditor(ChequeRow? cheque)
    {
        var win = new ChequeEditWindow(cheque) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) Reload();
    }

    private void Write_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChequeRow r && r.Status == "DRAFT") OpenEditor(r);
    }

    private void Grid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ChequeGrid.SelectedItem is ChequeRow r && r.Status == "DRAFT" &&
            e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase)
            OpenEditor(r);
    }

    private void Void_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChequeRow r) StartVoid(r, null);
    }

    private void StartVoid(ChequeRow r, string? presetReason)
    {
        var summary = $"Cheque No. {r.NumberText}  \u00B7  {r.PayeeText}  \u00B7  {Money.Currency} {r.AmountText}  \u00B7  {r.BankText}";
        string? warning = r.Status == "PRINTED"
            ? "This cheque has already been printed. Make sure the paper cheque is destroyed or marked as cancelled. " +
              "Voiding a printed cheque is highlighted for the Admin."
            : null;

        var win = new VoidWindow("Void cheque", summary, warning,
                                 (_, code, note) => AppDb.Cheques().Void(r.Id, code, note), null, presetReason)
        { Owner = Window.GetWindow(this) };

        if (win.ShowDialog() == true) Reload();
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ChequeRow r || r.Status != "DRAFT") return;

        var win = new PrintChequeWindow(r) { Owner = Window.GetWindow(this) };
        win.ShowDialog();
        Reload();

        if (win.WantsVoid) StartVoid(r, "MISPRINT");      // the leaf was spoiled: void with "Misprint" pre-selected
    }

    private void Spoil_Click(object sender, RoutedEventArgs e)
    {
        var books = AppDb.Cheques().OpenBooks();
        if (books.Count == 0)
        {
            MessageBox.Show("There is no cheque book with unused numbers.", "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var win = new VoidWindow("Skip a damaged leaf",
            "Use this when a blank cheque leaf is torn, spoiled or lost. Its number is recorded as void, " +
            "so the cheque book has no unexplained gaps.",
            null,
            (bookId, code, note) => AppDb.Cheques().SpoilNextLeaf(bookId!.Value, code, note),
            books)
        { Owner = Window.GetWindow(this) };

        if (win.ShowDialog() == true) Reload();
    }
}