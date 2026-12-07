using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac.Views;

// The cheque leaf on the home page (the same as Windows): this is a cheque printing program, so the person can
// write a cheque and print it as soon as they sign in. It saves exactly like the "Write cheque" window.
// "Invoice & files…" opens the invoice number and files under the leaf; they are saved with the cheque. The
// arrows on the leaf go back through the account's cheques: a draft can be changed there, a printed or void
// one is only shown.
public partial class HomeView
{
    private CalendarItem? _quickPlan;           // the planned payment this cheque is for (clicked on the right)
    private bool _quickBusy;
    private bool _quickReady;

    // The book used last stays chosen while the program is open
    private static long? _lastBookId;

    private Window? OwnerWindow => TopLevel.GetTopLevel(this) as Window;

    private void SetUpQuickCheque()
    {
        var canWrite = Perms.Can(Permissions.ChequeWrite);
        QuickCard.IsVisible = canWrite;
        ActionsCard.IsVisible = !canWrite;
        if (!canWrite) return;

        if (!_quickReady)
        {
            QuickLeaf.Changed += HideQuickError;
            QuickLeaf.EnterPressed += () => _ = SaveQuickAsync(print: QuickPrintButton.IsVisible);
            QuickLeaf.ViewChanged += ShowViewButtons;
            QuickPapers.ShowError = ShowQuickError;
            QuickPapers.ShowMemo = false;          // the memo is written on the leaf
            QuickPapers.Compact = true;            // one line, so the card does not need to scroll
            QuickPapers.Load(null);
            _quickReady = true;
        }
        LoadQuickBooks();
        ShowViewButtons();
    }

    private void LoadQuickBooks()
    {
        try
        {
            var books = Db.Cheques().OpenBooks();
            QuickLeaf.LoadNew(books, _lastBookId, Session.IsAdmin);
            QuickSaveButton.IsEnabled = books.Count > 0;
            QuickPrintButton.IsEnabled = books.Count > 0;
        }
        catch (Exception ex) { ShowQuickError("The cheque books could not be read: " + ex.Message); }
    }

    // ===== The buttons follow what is on the leaf: a new cheque, a draft, or a printed or void one =====

    private void ShowViewButtons()
    {
        var viewing = QuickLeaf.Viewing;
        var locked = QuickLeaf.IsLocked;
        HideQuickError();
        QuickDoneText.IsVisible = false;
        if (viewing != null)
        {
            _quickPlan = null;
            QuickPlanBar.IsVisible = false;
        }

        // The invoice number and files of the cheque on the leaf (a new one: empty)
        QuickPapers.Load(viewing);
        PapersStrip.IsVisible = viewing != null && (!string.IsNullOrWhiteSpace(viewing.InvoiceRef) || viewing.AttachmentCount > 0);
        PapersButton.IsVisible = !(locked && viewing is { Status: "VOID" } && viewing.AttachmentCount == 0 && string.IsNullOrWhiteSpace(viewing.InvoiceRef));
        UpdatePapersButton();

        var canPrint = Perms.Can(Permissions.ChequePrint);
        QuickSaveButton.IsVisible = !locked;
        QuickPrintButton.IsVisible = !locked && canPrint;
        QuickSaveButton.Content = viewing == null ? "Save draft" : "Save changes";
        QuickClearButton.Content = viewing == null ? "Clear" : "New cheque";
        QuickOpenButton.IsVisible = locked;
        QuickReprintButton.IsVisible = locked && viewing is { Status: "PRINTED", ByHand: false } && Perms.Can(Permissions.ChequeReprint);
    }

    // ===== Invoice & files =====

    private void PapersToggle_Click(object? sender, RoutedEventArgs e)
    {
        PapersStrip.IsVisible = !PapersStrip.IsVisible;
        if (PapersStrip.IsVisible) QuickPapers.FindControl<TextBox>("InvoiceBox")?.Focus();
        UpdatePapersButton();
    }

    // The button says what is filled in, so it is seen even when the strip is closed
    private void UpdatePapersButton()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(QuickPapers.InvoiceRef)) parts.Add(QuickPapers.InvoiceRef!.Trim());
        if (QuickPapers.FileCount > 0) parts.Add(QuickPapers.FileCount == 1 ? "1 file" : $"{QuickPapers.FileCount} files");
        PapersButtonText.Text = parts.Count == 0 ? "📎 Invoice & files…" : "📎 Invoice & files · " + string.Join(" · ", parts);
    }

    // ===== A payment on the right fills the leaf =====

    private void Due_Released(object? sender, PointerReleasedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not CalendarItem item) return;

        // A draft is written already: open its print window. Anything else that is done: the calendar.
        if (item.Kind == CalendarItem.Draft && item.ChequeId is long draftId)
        {
            if (Db.Cheques().Get(draftId) is { Status: "DRAFT" } draft) _ = PrintAsync(draft);
            return;
        }
        if (!item.IsPlanned || !item.NeedsAction || !Perms.Can(Permissions.ChequeWrite))
        {
            Main?.ShowPage("calendar");
            return;
        }

        if (QuickLeaf.Viewing != null) QuickLeaf.BackToNew();
        HideQuickError();
        _quickPlan = item;
        QuickLeaf.Prefill(item.BankAccountId, item.PayeeId, item.PayeeName, item.AmountCents,
                          item.Date < DateTime.Today ? DateTime.Today : item.Date, item.Note);
        QuickPlanText.Text = $"For the planned payment to {item.PayeeName} of {item.Date.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}";
        QuickPlanBar.IsVisible = true;
        QuickLeaf.FocusAmount();
    }

    private void QuickClear_Click(object? sender, RoutedEventArgs e) => ClearQuickForm();

    // Back to a new, empty cheque
    private void ClearQuickForm()
    {
        _quickPlan = null;
        QuickPlanBar.IsVisible = false;
        if (QuickLeaf.Viewing != null) QuickLeaf.BackToNew();     // the buttons follow (ViewChanged)
        else
        {
            QuickLeaf.Clear();
            QuickLeaf.Date = DateTime.Today;
            QuickPapers.Load(null);
            PapersStrip.IsVisible = false;
            UpdatePapersButton();
        }
        HideQuickError();
    }

    // ===== A printed or void cheque on the leaf =====

    private void QuickOpen_Click(object? sender, RoutedEventArgs e)
    {
        if (QuickLeaf.Viewing is { } c) Main?.ShowCheques(c.Status == "VOID" ? "VOID" : "PRINTED");
    }

    private async void QuickReprint_Click(object? sender, RoutedEventArgs e)
    {
        if (OwnerWindow is not Window owner || QuickLeaf.Viewing is not { Status: "PRINTED" } c ||
            !Perms.Allowed(Permissions.ChequeReprint, owner)) return;
        await new PrintChequeWindow(c, reprint: true).ShowDialog(owner);
        await RefreshAfterChangeAsync();
    }

    // ===== Saving =====

    private void ShowQuickError(string message)
    {
        QuickDoneText.IsVisible = false;
        QuickErrorText.Text = "⚠  " + message;
        QuickErrorBanner.IsVisible = true;
    }

    private void HideQuickError()
    {
        if (QuickErrorBanner != null) QuickErrorBanner.IsVisible = false;
    }

    private void QuickSave_Click(object? sender, RoutedEventArgs e) => _ = SaveQuickAsync(print: false);
    private void QuickPrint_Click(object? sender, RoutedEventArgs e) => _ = SaveQuickAsync(print: true);

    private async Task SaveQuickAsync(bool print)
    {
        if (_quickBusy || QuickLeaf.IsLocked) return;
        HideQuickError();
        QuickDoneText.IsVisible = false;

        if (!Perms.Allowed(Permissions.ChequeWrite, OwnerWindow)) return;
        var draft = QuickLeaf.Viewing;
        var book = QuickLeaf.Book;
        if (draft == null && book == null) { ShowQuickError("Choose the bank account and cheque book."); return; }
        if (QuickLeaf.NumberProblem() is string numberProblem) { ShowQuickError(numberProblem); return; }
        if (QuickLeaf.Date is not DateTime date) { ShowQuickError("Type the cheque date (day, month and year)."); return; }
        if (QuickLeaf.ChosenPayee() is not Payee payee)
        {
            ShowQuickError("Choose the payee from the list. If they are not there, choose “+ Add new payee…” at the top of the list.");
            QuickLeaf.FocusPayee();
            return;
        }
        if (!QuickLeaf.TryAmount(out var cents))
        {
            ShowQuickError("Enter a valid amount greater than zero, for example 1,250.50.");
            QuickLeaf.FocusAmount();
            return;
        }
        if (!Session.IsAdmin && Session.Access.AmountProblem(cents) is string limit) { ShowQuickError(limit); return; }

        var memo = QuickLeaf.Memo;
        var number = QuickLeaf.ChosenNumber;
        var crossing = QuickLeaf.Crossing;
        var invoice = QuickPapers.InvoiceRef;
        var plan = _quickPlan;
        long id;
        string? filesProblem = null;
        _quickBusy = true;
        try
        {
            var service = Db.Cheques();
            if (draft == null)
            {
                var bookId = book!.BookId;
                id = await Task.Run(() => service.CreateDraft(bookId, payee.Id, cents, date, invoice, memo, number, crossing));
                _lastBookId = bookId;
                filesProblem = SaveQuickFiles(() => QuickPapers.SaveFiles(id));
            }
            else
            {
                // A draft looked at with the arrows: the same steps as the cheque window
                id = draft.Id;
                if (number is int n) service.ChangeNumber(id, n);        // first, so a number already in use stops the save
                service.UpdateDraft(id, payee.Id, cents, date);
                if (crossing != draft.Crossing) service.SetCrossing(id, crossing);
                QuickPapers.Memo = memo;
                var savedId = id;
                filesProblem = SaveQuickFiles(() => QuickPapers.Apply(savedId));
            }
        }
        catch (InvalidOperationException ex) { ShowQuickError(ex.Message); return; }
        catch (ArgumentException ex) { ShowQuickError(ex.Message); return; }
        catch (Exception ex) { ShowQuickError("Could not save: " + ex.Message); return; }
        finally { _quickBusy = false; }

        // The cheque is saved already: a problem with the files must not lose it, so it is only told
        if (filesProblem != null)
            await Dialogs.Info(OwnerWindow, "The cheque was saved, but its invoice details or files could not be: " + filesProblem +
                               "\n\nOpen it again from Cheques › More › Invoice and files to try again.", "Cheque saved");

        await LinkPlanAsync(plan, id);
        await AfterSavedAsync(id, print);
    }

    private static string? SaveQuickFiles(Action save)
    {
        try { save(); return null; }
        catch (Exception ex) { return ex.Message; }
    }

    // The planned payment now has its cheque (as when it is written from the calendar)
    private async Task LinkPlanAsync(CalendarItem? plan, long chequeId)
    {
        if (plan?.PlannedId is not long planId) return;
        try { await Task.Run(() => Db.Calendar().MarkWritten(planId, plan.Date, chequeId)); }
        catch (Exception ex)
        {
            await Dialogs.Info(OwnerWindow, "The cheque was saved, but the planned payment could not be updated: " + ex.Message, "Cheque System");
        }
    }

    // Back to a new cheque, show what was saved, and print it when asked
    private async Task AfterSavedAsync(long id, bool print)
    {
        var saved = Db.Cheques().Get(id);
        LoadQuickBooks();                                   // a new cheque again; the book's next number has moved on
        ClearQuickForm();
        ShowViewButtons();
        if (saved != null)
        {
            QuickDoneText.Text = $"✓  Cheque No. {saved.NumberText} to {saved.PayeeText} for {Money.Currency} {saved.AmountText} " +
                                 (print ? "was saved." : "was saved as a draft. Print it with “Print drafts”.");
            QuickDoneText.IsVisible = true;
        }
        await RefreshAfterChangeAsync();
        if (print && saved is { Status: "DRAFT" }) await PrintAsync(saved);
        else QuickLeaf.FocusPayee();
    }

    private async Task RefreshAfterChangeAsync()
    {
        _ = LoadDueAsync();
        Main?.RefreshDraftCount();
        await LoadNumbersAsync();
    }

    // The print window, as everywhere else
    private async Task PrintAsync(ChequeRow cheque)
    {
        if (OwnerWindow is not Window owner) return;
        var win = new PrintChequeWindow(cheque);
        await win.ShowDialog(owner);

        if (win.WantsEdit && Db.Cheques().Get(cheque.Id) is { Status: "DRAFT" } draft)
        {
            var edit = new ChequeEditWindow(draft);
            await edit.ShowDialog(owner);
            if (edit.Saved && edit.PrintAfterSave && Db.Cheques().Get(cheque.Id) is { Status: "DRAFT" } again)
            {
                await PrintAsync(again);
                return;
            }
        }
        else if (win.WantsVoid)
        {
            // The leaf was spoiled while printing: void it, the same way as on the Cheques page
            var summary = $"Cheque No. {cheque.NumberText}  ·  {cheque.PayeeText}  ·  {Money.Currency} {cheque.AmountText}  ·  {cheque.BankText}";
            var voidWin = new VoidWindow("Void cheque", summary, null,
                                         (_, code, note) => Db.Cheques().Void(cheque.Id, code, note), null, "MISPRINT");
            await voidWin.ShowDialog(owner);
        }

        LoadQuickBooks();                                   // a new cheque again
        ShowViewButtons();
        if (Db.Cheques().Get(cheque.Id) is { Status: "PRINTED" } after)
        {
            QuickDoneText.Text = $"✓  Cheque No. {after.NumberText} to {after.PayeeText} for {Money.Currency} {after.AmountText} was printed.";
            QuickDoneText.IsVisible = true;
        }
        await RefreshAfterChangeAsync();
        QuickLeaf.FocusPayee();
    }
}
