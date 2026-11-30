using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cheque.Core;

namespace Cheque.Mac.Views;

public partial class ChequesView : UserControl
{
    public ChequesView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Reload();
    }

    // Only the Admin sees "Delete" on unprinted drafts
    public bool IsAdmin => Session.IsAdmin;

    private Window Owner => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("No window.");

    private string? SelectedStatus()
        => ChipDraft.IsChecked == true ? "DRAFT"
         : ChipPrinted.IsChecked == true ? "PRINTED"
         : ChipVoid.IsChecked == true ? "VOID"
         : null;

    private void Filter_Changed(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true }) Reload();
    }

    private void Search_Changed(object? sender, TextChangedEventArgs e) => Reload();

    public void Reload()
    {
        try
        {
            var search = SearchBox.Text ?? "";
            var list = Db.Cheques().List(search, SelectedStatus());
            ChequeGrid.ItemsSource = list;
            EmptyText.IsVisible = list.Count == 0;
            EmptyText.Text = search.Trim().Length > 0 || SelectedStatus() != null
                ? "No cheques match your filters."
                : "No cheques yet. Click \"Write cheque\" to write the first one.";

            var notVoid = list.Where(r => r.Status != "VOID").ToList();
            SummaryText.Text = list.Count == 0 ? ""
                : $"{list.Count} {(list.Count == 1 ? "cheque" : "cheques")}" + (list.Count >= 500 ? " (the latest 500)" : "") +
                  $"  ·  {Money.Currency} {Money.Format(notVoid.Sum(r => r.AmountCents ?? 0))} not counting void ones";
        }
        catch (Exception ex) { SummaryText.Text = "Could not load cheques: " + ex.Message; }
    }

    // From Home: show one status (drafts waiting), or start a new cheque straight away
    public void Start(string? status, bool writeNew)
    {
        (status switch { "DRAFT" => ChipDraft, "PRINTED" => ChipPrinted, "VOID" => ChipVoid, _ => ChipAll }).IsChecked = true;
        if (writeNew) Avalonia.Threading.Dispatcher.UIThread.Post(async () => await OpenEditor(null));
    }

    // Opens a cheque found elsewhere (Find): a draft opens for editing; others are selected in the list
    public async Task Show(long chequeId)
    {
        var found = Db.Cheques().Get(chequeId);
        if (found == null) return;
        ChipAll.IsChecked = true;
        SearchBox.Text = found.NumberText;          // shows this cheque even when it is older than the latest 500
        Reload();
        var row = (ChequeGrid.ItemsSource as IEnumerable<ChequeRow>)?.FirstOrDefault(r => r.Id == chequeId);
        if (row == null) return;
        ChequeGrid.SelectedItem = row;
        ChequeGrid.ScrollIntoView(row, null);
        if (row.CanEdit) await OpenEditor(row);
        else await ShowPrint(row);
    }

    public async Task OpenEditor(ChequeRow? cheque)
    {
        var win = new ChequeEditWindow(cheque);
        await win.ShowDialog(Owner);
        if (!win.Saved) return;
        Reload();

        // "Save and print": the print screen of the cheque that was just saved
        if (win.PrintAfterSave && win.SavedChequeId is long id && Db.Cheques().Get(id) is { Status: "DRAFT" } saved)
            await ShowPrint(saved);
    }

    // The print screen: preview, choices and the Print button. A printed cheque can be reprinted from there.
    public async Task ShowPrint(ChequeRow r, bool reprint = false)
    {
        var win = new PrintChequeWindow(r, reprint);
        await win.ShowDialog(Owner);
        Reload();
        if (win.WantsVoid) await StartVoid(r, "MISPRINT");                 // the leaf was spoiled while printing
        else if (win.WantsEdit && Db.Cheques().Get(r.Id) is { CanEdit: true } draft) await OpenEditor(draft);
    }

    private async void Print_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ChequeRow r) await ShowPrint(r);
    }

    // A printed cheque that jammed or came out blank: print it again on the same leaf
    private async void Reprint_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ChequeRow { Status: "PRINTED" } r) await ShowPrint(r, true);
    }

    private async void Write_Click(object? sender, RoutedEventArgs e) => await OpenEditor(null);

    private async void Edit_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ChequeRow { CanEdit: true } r) await OpenEditor(r);
    }

    private async void Grid_DoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (e.Source is Control c && c.FindAncestorOfType<Button>(true) != null) return;   // a double click on a link button
        if (ChequeGrid.SelectedItem is not ChequeRow r) return;
        if (r.CanEdit) await OpenEditor(r);
        else await ShowPrint(r);                                            // a printed or void cheque: look at it
    }

    // Admin only: deletes an unprinted draft, so its cheque number (its leaf) is used for the next cheque
    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ChequeRow { CanEdit: true } r) return;
        if (!Session.IsAdmin)
        {
            await Dialogs.Info(Owner, "Only the Admin can delete a draft cheque. You can void it instead.", "Delete draft");
            return;
        }
        if (!await Dialogs.YesNo(Owner,
                $"Delete draft cheque No. {r.NumberText}?\n\n{r.PayeeText}  ·  {Money.Currency} {r.AmountText}  ·  {r.BankText}\n\n" +
                $"The draft is removed and number {r.NumberText} is used for the next cheque written from this book, " +
                "so keep that leaf in the cheque book. This is recorded in the activity log.",
                "Delete draft", warning: true)) return;
        try { Db.Cheques().DeleteDraft(r.Id); }
        catch (Exception ex) { await Dialogs.Warn(Owner, ex.Message, "Delete draft"); }
        Reload();
    }

    private async void Void_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ChequeRow r) await StartVoid(r, null);
    }

    private async Task StartVoid(ChequeRow r, string? presetReason)
    {
        if (r.Status == "VOID") { await Dialogs.Info(Owner, "This cheque is already void."); return; }

        var summary = $"Cheque No. {r.NumberText}  ·  {r.PayeeText}  ·  {Money.Currency} {r.AmountText}  ·  {r.BankText}";
        var warning = r.Status == "PRINTED"
            ? "This cheque has already been printed. Make sure the paper cheque is destroyed or marked as cancelled. " +
              "Voiding a printed cheque is highlighted for the Admin."
            : null;
        var win = new VoidWindow("Void cheque", summary, warning, (_, code, note) => Db.Cheques().Void(r.Id, code, note), null, presetReason);
        await win.ShowDialog(Owner);
        if (win.Done) Reload();
    }

    private async void Spoil_Click(object? sender, RoutedEventArgs e)
    {
        var books = Db.Cheques().OpenBooks();
        if (books.Count == 0)
        {
            await Dialogs.Info(Owner, "There is no cheque book with unused numbers.");
            return;
        }
        var win = new VoidWindow("Skip a damaged leaf",
            "Use this when a blank cheque leaf is torn, spoiled or lost. Its number is recorded as void, " +
            "so the cheque book has no unexplained gaps.",
            null, (bookId, code, note) => Db.Cheques().SpoilNextLeaf(bookId!.Value, code, note), books);
        await win.ShowDialog(Owner);
        if (win.Done) Reload();
    }
}
