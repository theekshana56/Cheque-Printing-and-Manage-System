using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

// The cheque leaf on the home page: this is a cheque printing program, so the person can write a cheque and
// print it as soon as they sign in. It saves exactly like the "Write cheque" window (same checks, same number,
// same activity log); "More options…" opens that window for the invoice number and files.
public partial class HomePage
{
    private CalendarItem? _quickPlan;           // the planned payment this cheque is for (clicked on the left)
    private bool _quickBusy;
    private bool _quickReady;

    // The book used last on this PC stays chosen while the program is open
    private static long? _lastBookId;

    private void SetUpQuickCheque()
    {
        var canWrite = Perms.Can(Permissions.ChequeWrite);
        QuickCard.Visibility = canWrite ? Visibility.Visible : Visibility.Collapsed;
        ActionsCard.Visibility = canWrite ? Visibility.Collapsed : Visibility.Visible;
        if (!canWrite) return;

        // A role that may write but not print saves drafts only; someone else prints them
        QuickPrintButton.Visibility = Perms.Can(Permissions.ChequePrint) ? Visibility.Visible : Visibility.Collapsed;
        if (!_quickReady)
        {
            QuickLeaf.Changed += HideQuickMessages;
            QuickLeaf.EnterPressed += () => _ = SaveQuickAsync(print: QuickPrintButton.Visibility == Visibility.Visible);
            _quickReady = true;
        }
        LoadQuickBooks();
    }

    private void LoadQuickBooks()
    {
        try
        {
            var books = AppDb.Cheques().OpenBooks();
            QuickLeaf.LoadNew(books, _lastBookId, Session.Role == "admin");
            QuickSaveButton.IsEnabled = books.Count > 0;
            QuickPrintButton.IsEnabled = books.Count > 0;
        }
        catch (Exception ex) { ShowQuickError("The cheque books could not be read: " + ex.Message); }
    }

    // ===== A payment on the left fills the leaf =====

    private void Due_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not CalendarItem item) return;

        // A draft is written already: open its print preview. Anything else that is done: the calendar.
        if (item.Kind == CalendarItem.Draft && item.ChequeId is long draftId)
        {
            if (AppDb.Cheques().Get(draftId) is { Status: "DRAFT" } draft) _ = PrintAsync(draft);
            return;
        }
        if (!item.IsPlanned || !item.NeedsAction || !Perms.Can(Permissions.ChequeWrite))
        {
            Main?.GoTo("calendar");
            return;
        }

        HideQuickMessages();
        _quickPlan = item;
        QuickLeaf.Prefill(item.BankAccountId, item.PayeeId, item.PayeeName, item.AmountCents,
                          item.Date < DateTime.Today ? DateTime.Today : item.Date, item.Note);
        QuickPlanText.Text = $"For the planned payment to {item.PayeeName} of {item.Date:d MMM yyyy}";
        QuickPlanBar.Visibility = Visibility.Visible;
        QuickLeaf.FocusAmount();
    }

    private void QuickClear_Click(object sender, RoutedEventArgs e) => ClearQuickForm();

    private void ClearQuickForm()
    {
        _quickPlan = null;
        QuickPlanBar.Visibility = Visibility.Collapsed;
        QuickLeaf.Clear();
        QuickLeaf.Date = DateTime.Today;
        HideQuickMessages();
    }

    // ===== Saving =====

    private void ShowQuickError(string message)
    {
        QuickDoneText.Visibility = Visibility.Collapsed;
        QuickErrorText.Text = "⚠  " + message;
        QuickErrorBanner.Visibility = Visibility.Visible;
    }

    private void HideQuickMessages()
    {
        if (QuickErrorBanner == null) return;
        QuickErrorBanner.Visibility = Visibility.Collapsed;
    }

    private void QuickSave_Click(object sender, RoutedEventArgs e) => _ = SaveQuickAsync(print: false);
    private void QuickPrint_Click(object sender, RoutedEventArgs e) => _ = SaveQuickAsync(print: true);

    private async Task SaveQuickAsync(bool print)
    {
        if (_quickBusy) return;
        HideQuickMessages();
        QuickDoneText.Visibility = Visibility.Collapsed;

        if (!Perms.Check(Permissions.ChequeWrite, this)) return;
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
        if (Perms.AmountProblem(cents) is string limit) { ShowQuickError(limit); return; }

        var memo = QuickLeaf.Memo;
        var number = QuickLeaf.ChosenNumber;
        var crossing = QuickLeaf.Crossing;
        var plan = _quickPlan;
        long id;
        _quickBusy = true;
        try
        {
            id = await Task.Run(() => AppDb.Cheques().CreateDraft(book.BookId, payee.Id, cents, date, null, memo, number, crossing));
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
        try { await Task.Run(() => AppDb.Calendar().MarkWritten(planId, plan.Date, chequeId)); }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "The cheque was saved, but the planned payment could not be updated: " + ex.Message,
                            "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Empty the leaf for the next cheque, show what was saved, and print it when asked
    private async Task AfterSavedAsync(long id, bool print)
    {
        var saved = AppDb.Cheques().Get(id);
        ClearQuickForm();
        LoadQuickBooks();                                   // the book's next number has moved on
        if (saved != null)
        {
            QuickDoneText.Text = $"✓  Cheque No. {saved.NumberText} to {saved.PayeeText} for {Money.Currency} {saved.AmountText} " +
                                 (print ? "was saved." : "was saved as a draft. Print it with “Print drafts”.");
            QuickDoneText.Visibility = Visibility.Visible;
        }
        await RefreshAfterChangeAsync();
        if (print && saved is { Status: "DRAFT" }) await PrintAsync(saved);
        else QuickLeaf.FocusPayee();
    }

    private async Task RefreshAfterChangeAsync()
    {
        _ = LoadDueAsync();
        if (Main != null) _ = Main.RefreshDraftCountAsync();
        await LoadNumbersAsync(Session.Role == "admin");
    }

    // The print preview, with its Print button, as everywhere else
    private async Task PrintAsync(ChequeRow cheque)
    {
        var owner = Window.GetWindow(this);
        var win = new ChequePreviewWindow(cheque) { Owner = owner };
        win.ShowDialog();

        if (win.WantsEdit && AppDb.Cheques().Get(cheque.Id) is { Status: "DRAFT" } draft)
        {
            var edit = new ChequeEditWindow(draft) { Owner = owner };
            if (edit.ShowDialog() == true && edit.PrintAfterSave && AppDb.Cheques().Get(cheque.Id) is { Status: "DRAFT" } again)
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
                                         (_, code, note) => AppDb.Cheques().Void(cheque.Id, code, note), null, "MISPRINT")
            { Owner = owner };
            voidWin.ShowDialog();
        }

        if (AppDb.Cheques().Get(cheque.Id) is { } after && after.Status == "PRINTED")
        {
            QuickDoneText.Text = $"✓  Cheque No. {after.NumberText} to {after.PayeeText} for {Money.Currency} {after.AmountText} was printed.";
            QuickDoneText.Visibility = Visibility.Visible;
        }
        LoadQuickBooks();
        await RefreshAfterChangeAsync();
        QuickLeaf.FocusPayee();
    }

    // "More options…": the full cheque window, starting with what is on the leaf here
    private void QuickMore_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.ChequeWrite, this)) return;
        var prefill = new ChequePrefill
        {
            PayeeId = QuickLeaf.ChosenPayee()?.Id ?? 0,
            AmountCents = QuickLeaf.TryAmount(out var c) ? c : 0,
            Date = QuickLeaf.Date ?? DateTime.Today,
            BankAccountId = QuickLeaf.BankAccountId,
            Memo = QuickLeaf.Memo
        };
        var plan = _quickPlan;
        var win = new ChequeEditWindow(null, prefill) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() != true || win.SavedChequeId is not long id) return;
        _ = FinishMoreAsync(plan, id, win.PrintAfterSave);
    }

    private async Task FinishMoreAsync(CalendarItem? plan, long id, bool print)
    {
        await LinkPlanAsync(plan, id);
        await AfterSavedAsync(id, print);
    }
}
