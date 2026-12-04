using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac.Views;

// The cheque leaf on the home page (the same as Windows): this is a cheque printing program, so the person can
// write a cheque and print it as soon as they sign in. It saves exactly like the "Write cheque" window; "More
// options…" opens that window for the invoice number and files.
public partial class HomeView
{
    private CalendarItem? _quickPlan;           // the planned payment this cheque is for (clicked on the left)
    private bool _quickBusy;

    // The book used last stays chosen while the program is open
    private static long? _lastBookId;

    private Window? OwnerWindow => TopLevel.GetTopLevel(this) as Window;

    private void SetUpQuickCheque()
    {
        var canWrite = Perms.Can(Permissions.ChequeWrite);
        QuickCard.IsVisible = canWrite;
        ActionsCard.IsVisible = !canWrite;
        if (!canWrite) return;

        // A role that may write but not print saves drafts only; someone else prints them
        QuickPrintButton.IsVisible = Perms.Can(Permissions.ChequePrint);
        QuickLeaf.Changed += HideQuickError;
        QuickLeaf.EnterPressed += () => _ = SaveQuickAsync(print: QuickPrintButton.IsVisible);
        LoadQuickBooks();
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

    // ===== A payment on the left fills the leaf =====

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

        HideQuickError();
        _quickPlan = item;
        QuickLeaf.Prefill(item.BankAccountId, item.PayeeId, item.PayeeName, item.AmountCents,
                          item.Date < DateTime.Today ? DateTime.Today : item.Date, item.Note);
        QuickPlanText.Text = $"For the planned payment to {item.PayeeName} of {item.Date.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}";
        QuickPlanBar.IsVisible = true;
        QuickLeaf.FocusAmount();
    }

    private void QuickClear_Click(object? sender, RoutedEventArgs e) => ClearQuickForm();

    private void ClearQuickForm()
    {
        _quickPlan = null;
        QuickPlanBar.IsVisible = false;
        QuickLeaf.Clear();
        QuickLeaf.Date = DateTime.Today;
        HideQuickError();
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
        if (_quickBusy) return;
        HideQuickError();
        QuickDoneText.IsVisible = false;

        if (!Perms.Allowed(Permissions.ChequeWrite, OwnerWindow)) return;
        if (QuickLeaf.Book is not BookChoice book) { ShowQuickError("Choose the bank account and cheque book."); return; }
        if (QuickLeaf.NumberProblem() is string numberProblem) { ShowQuickError(numberProblem); return; }
        if (QuickLeaf.Date is not DateTime date) { ShowQuickError("Type the cheque date (day, month and year)."); return; }
        if (QuickLeaf.ChosenPayee() is not Payee payee)
        {
            ShowQuickError("Choose the payee from the list. If they are not there, click “+ New”.");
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
        var plan = _quickPlan;
        long id;
        _quickBusy = true;
        try
        {
            id = await Task.Run(() => Db.Cheques().CreateDraft(book.BookId, payee.Id, cents, date, null, memo, number, crossing));
        }
        catch (InvalidOperationException ex) { ShowQuickError(ex.Message); return; }
        catch (ArgumentException ex) { ShowQuickError(ex.Message); return; }
        catch (Exception ex) { ShowQuickError("Could not save: " + ex.Message); return; }
        finally { _quickBusy = false; }

        _lastBookId = book.BookId;
        await LinkPlanAsync(plan, id);
        await AfterSavedAsync(id, print);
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

    private async Task AfterSavedAsync(long id, bool print)
    {
        var saved = Db.Cheques().Get(id);
        ClearQuickForm();
        LoadQuickBooks();                                   // the book's next number has moved on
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

        if (Db.Cheques().Get(cheque.Id) is { Status: "PRINTED" } after)
        {
            QuickDoneText.Text = $"✓  Cheque No. {after.NumberText} to {after.PayeeText} for {Money.Currency} {after.AmountText} was printed.";
            QuickDoneText.IsVisible = true;
        }
        LoadQuickBooks();
        await RefreshAfterChangeAsync();
        QuickLeaf.FocusPayee();
    }

    // "More options…": the full cheque window, starting with what is on the leaf here
    private async void QuickMore_Click(object? sender, RoutedEventArgs e)
    {
        if (OwnerWindow is not Window owner || !Perms.Allowed(Permissions.ChequeWrite, owner)) return;
        var prefill = new ChequePrefill
        {
            PayeeId = QuickLeaf.ChosenPayee()?.Id ?? 0,
            AmountCents = QuickLeaf.TryAmount(out var c) ? c : 0,
            Date = QuickLeaf.Date ?? DateTime.Today,
            BankAccountId = QuickLeaf.BankAccountId,
            Memo = QuickLeaf.Memo
        };
        var plan = _quickPlan;
        var win = new ChequeEditWindow(null, prefill);
        await win.ShowDialog(owner);
        if (!win.Saved || win.SavedChequeId is not long id) return;
        await LinkPlanAsync(plan, id);
        await AfterSavedAsync(id, win.PrintAfterSave);
    }
}
