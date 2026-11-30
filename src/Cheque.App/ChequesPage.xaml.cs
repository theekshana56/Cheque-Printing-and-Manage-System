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
    private FindRequest? _request;

    // Only the Admin sees "Delete" on unprinted drafts
    public bool IsAdmin { get; } = Session.Role == "admin";

    // status: open with this filter ("DRAFT", "PRINTED", "VOID"); writeNew: open "Write cheque" straight away;
    // request: what Find asked for (open a cheque, write one for a payee, show a payee's cheques)
    public ChequesPage(string? status = null, bool writeNew = false, FindRequest? request = null)
    {
        InitializeComponent();
        _writeNew = writeNew;
        _request = request;
        if (request?.Action == "search") SearchBox.Text = request.Text ?? "";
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
        if (_request is { } request)
        {
            _request = null;
            Dispatcher.BeginInvoke(new Action(() => DoFound(request)), DispatcherPriority.ContextIdle);
        }
    }

    // Carries out what was chosen in Find
    private void DoFound(FindRequest request)
    {
        if (request.Action == "search") return;
        if (request.Action == "write")
        {
            OpenEditor(null, request.Prefill);
            return;
        }

        var r = AppDb.Cheques().Get(request.Id);
        if (r == null) return;
        ChequeGrid.SelectedItem = (ChequeGrid.ItemsSource as System.Collections.IEnumerable)?
            .OfType<ChequeRow>().FirstOrDefault(x => x.Id == r.Id);
        if (ChequeGrid.SelectedItem != null) ChequeGrid.ScrollIntoView(ChequeGrid.SelectedItem);

        switch (request.Action)
        {
            case "edit" when r.CanEdit:
                OpenEditor(r);
                break;
            case "void" when r.Status != "VOID":
                StartVoid(r, null);
                break;
            case "reprint" when r.Status == "PRINTED":
                ShowPreview(r, true);
                break;
            default:
                if (r.CanEdit && request.Action == "open") OpenEditor(r);
                else ShowPreview(r);
                break;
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

    private void OpenEditor(ChequeRow? cheque, ChequePrefill? prefill = null)
    {
        var win = new ChequeEditWindow(cheque, prefill) { Owner = Window.GetWindow(this) ?? Application.Current.MainWindow };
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
        if (((FrameworkElement)sender).DataContext is ChequeRow r && r.CanEdit) OpenEditor(r);
    }

    // Double-click: a draft opens for editing, a printed or void cheque opens in the preview
    private void Grid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ChequeGrid.SelectedItem is not ChequeRow r ||
            e.OriginalSource is System.Windows.Controls.Primitives.ButtonBase) return;
        if (r.CanEdit) OpenEditor(r);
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
        else if (win.WantsEdit && AppDb.Cheques().Get(r.Id) is { CanEdit: true } draft) OpenEditor(draft);
    }

    // Admin only: deletes an unprinted draft, so its cheque number (its leaf) is used for the next cheque
    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!IsAdmin || ((FrameworkElement)sender).DataContext is not ChequeRow { CanEdit: true } r) return;

        var answer = MessageBox.Show(Window.GetWindow(this),
            $"Delete draft cheque No. {r.NumberText}?\n\n{r.PayeeText}  \u00B7  {Money.Currency} {r.AmountText}  \u00B7  {r.BankText}\n\n" +
            $"The draft is removed and number {r.NumberText} is used for the next cheque written from this book, " +
            "so keep that leaf in the cheque book. This is recorded in the activity log.",
            "Delete draft", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            AppDb.Cheques().DeleteDraft(r.Id);
            Reload();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Delete draft", MessageBoxButton.OK, MessageBoxImage.Warning);
            Reload();
        }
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