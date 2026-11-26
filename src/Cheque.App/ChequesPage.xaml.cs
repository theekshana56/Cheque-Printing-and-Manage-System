using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Cheque.Core;

namespace Cheque.App;

public partial class ChequesPage : UserControl
{
    private bool _writeNew;

    // status: open with this filter ("DRAFT", "PRINTED", "VOID"); writeNew: open "Write cheque" straight away
    public ChequesPage(string? status = null, bool writeNew = false)
    {
        InitializeComponent();
        _writeNew = writeNew;
        switch (status)
        {
            case "DRAFT": ChipDraft.IsChecked = true; break;
            case "PRINTED": ChipPrinted.IsChecked = true; break;
            case "VOID": ChipVoid.IsChecked = true; break;
        }
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        Reload();
        if (_writeNew)
        {
            _writeNew = false;
            Dispatcher.BeginInvoke(new Action(() => OpenEditor(null)), DispatcherPriority.ContextIdle);
        }
    }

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

            var notVoid = list.Where(r => r.Status != "VOID").ToList();
            SummaryText.Text = list.Count == 0
                ? ""
                : $"{list.Count} {(list.Count == 1 ? "cheque" : "cheques")}" +
                  (list.Count >= 500 ? " (the latest 500)" : "") +
                  $"  \u00B7  {Money.Currency} {Money.Format(notVoid.Sum(r => r.AmountCents ?? 0))} not counting void ones";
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
        var win = new ChequeEditWindow(cheque) { Owner = Window.GetWindow(this) ?? Application.Current.MainWindow };
        if (win.ShowDialog() != true) return;
        Reload();

        // "Save and print": show the print preview of the cheque that was just saved, with its Print button
        if (win.PrintAfterSave && win.SavedChequeId is long id &&
            AppDb.Cheques().Get(id) is { Status: "DRAFT" } saved)
            ShowPreview(saved);
    }

    private void Write_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChequeRow r && r.Status == "DRAFT") OpenEditor(r);
    }

    // Double-click: a draft opens for editing, a printed or void cheque opens in the preview
    private void Grid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ChequeGrid.SelectedItem is not ChequeRow r ||
            e.OriginalSource is System.Windows.Controls.Primitives.ButtonBase) return;
        if (r.Status == "DRAFT") OpenEditor(r);
        else ShowPreview(r);
    }

    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChequeRow r) ShowPreview(r);
    }

    // The print preview. From there the person can print straight away, or go back to edit the draft.
    private void ShowPreview(ChequeRow r, bool reprint = false)
    {
        var win = new ChequePreviewWindow(r, reprint) { Owner = Window.GetWindow(this) ?? Application.Current.MainWindow };
        win.ShowDialog();
        Reload();

        if (win.WantsVoid) StartVoid(r, "MISPRINT");                // the leaf was spoiled while printing
        else if (win.WantsEdit && AppDb.Cheques().Get(r.Id) is { Status: "DRAFT" } draft) OpenEditor(draft);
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
        if (((FrameworkElement)sender).DataContext is ChequeRow r && r.Status == "DRAFT") ShowPreview(r);   // preview first
    }

    // A printed cheque that jammed or came out blank: print it again on the same leaf
    private void Reprint_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChequeRow r && r.Status == "PRINTED") StartPrint(r, true);
    }

    // Printing happens on the print preview screen (one screen: preview, choices and the Print button)
    private void StartPrint(ChequeRow r, bool reprint = false) => ShowPreview(r, reprint);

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