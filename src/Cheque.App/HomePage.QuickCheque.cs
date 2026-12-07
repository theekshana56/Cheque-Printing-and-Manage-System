using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

// The cheque leaf on the home page: this is a cheque printing program, so the person can write a cheque and
// print it as soon as they sign in. It saves exactly like the "Write cheque" window (same checks, same number,
// same activity log). The invoice, P.O. and note fields are below the leaf and save with
// the cheque. The arrows on the leaf go back through the account's cheques: a draft can be changed there, a
// printed or void one is only shown.
public partial class HomePage
{
    private CalendarItem? _quickPlan;           // the planned payment this cheque is for (clicked on the right)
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

        if (!_quickReady)
        {
            QuickLeaf.Changed += HideQuickMessages;
            QuickLeaf.EnterPressed += () => _ = SaveQuickAsync(print: QuickPrintButton.Visibility == Visibility.Visible);
            QuickLeaf.ViewChanged += ShowViewButtons;
            QuickLeaf.MemoChanged += () => QuickPapers.Memo = QuickLeaf.Memo;
            QuickPapers.MemoChanged += () => QuickLeaf.Memo = QuickPapers.Memo;
            QuickLeaf.ShowMemo = true;
            QuickLeaf.MatchRealChequeAspect = true;
            QuickPapers.ShowError = ShowQuickError;
            QuickPapers.ShowMemo = true;
            QuickPapers.Compact = true;
            QuickPapers.Load(null);
            _quickReady = true;
        }
        LoadQuickBooks();
        ShowViewButtons();
        FitQuickChequeSoon();
    }

    private void QuickCard_SizeChanged(object sender, SizeChangedEventArgs e) => FitQuickChequeSoon();
    private void QuickContentScroll_SizeChanged(object sender, SizeChangedEventArgs e) => FitQuickChequeSoon();
    private void QuickPapers_SizeChanged(object sender, SizeChangedEventArgs e) => FitQuickChequeSoon();

    private void FitQuickChequeSoon()
    {
        if (!QuickLeaf.MatchRealChequeAspect || !QuickContentScroll.IsLoaded) return;
        QuickContentScroll.Dispatcher.BeginInvoke(new Action(() =>
        {
            var viewportWidth = QuickContentScroll.ViewportWidth;
            if (viewportWidth <= 0) return;

            // Fill the whole width of the card so the cheque lines up with the invoice / P.O. / note fields
            // below it (same left and right margins). The leaf keeps its real-cheque shape, so its height
            // follows the width; if that makes the content taller than the card, the scroll bar appears.
            var fitWidth = viewportWidth;
            if (double.IsNaN(QuickLeaf.Width) || Math.Abs(QuickLeaf.Width - fitWidth) > 1) QuickLeaf.Width = fitWidth;
        }), System.Windows.Threading.DispatcherPriority.Loaded);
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

    // ===== The buttons follow what is on the leaf: a new cheque, a draft, or a printed or void one =====

    private void ShowViewButtons()
    {
        var viewing = QuickLeaf.Viewing;
        var locked = QuickLeaf.IsLocked;
        HideQuickMessages();
        QuickDoneText.Visibility = Visibility.Collapsed;
        if (viewing != null)
        {
            _quickPlan = null;
            QuickPlanBar.Visibility = Visibility.Collapsed;
        }

        // The invoice number, P.O. number and note of the cheque on the leaf (a new one: empty)
        QuickPapers.Load(viewing);
        FitQuickChequeSoon();

        var canPrint = Perms.Can(Permissions.ChequePrint);
        QuickSaveButton.Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
        QuickPrintButton.Visibility = !locked && canPrint ? Visibility.Visible : Visibility.Collapsed;
        QuickSaveButton.Content = viewing == null ? "Save draft" : "Save changes";
        QuickClearButton.Content = viewing == null ? "Clear" : "New cheque";
        QuickOpenButton.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        QuickReprintButton.Visibility = locked && viewing is { Status: "PRINTED", ByHand: false } && Perms.Can(Permissions.ChequeReprint)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    // ===== A payment on the right fills the leaf =====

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

        if (QuickLeaf.Viewing != null) QuickLeaf.BackToNew();
        HideQuickMessages();
        _quickPlan = item;
        QuickLeaf.Prefill(item.BankAccountId, item.PayeeId, item.PayeeName, item.AmountCents,
                          item.Date < DateTime.Today ? DateTime.Today : item.Date, item.Note);
        QuickPapers.Memo = item.Note;
        QuickPlanText.Text = $"For the planned payment to {item.PayeeName} of {item.Date:d MMM yyyy}";
        QuickPlanBar.Visibility = Visibility.Visible;
        QuickLeaf.FocusAmount();
    }

    private void QuickClear_Click(object sender, RoutedEventArgs e) => ClearQuickForm();

    // Back to a new, empty cheque
    private void ClearQuickForm()
    {
        _quickPlan = null;
        QuickPlanBar.Visibility = Visibility.Collapsed;
        if (QuickLeaf.Viewing != null) QuickLeaf.BackToNew();     // the buttons follow (ViewChanged)
        else
        {
            QuickLeaf.Clear();
            QuickLeaf.Date = DateTime.Today;
            QuickPapers.Load(null);
        }
        HideQuickMessages();
    }

    // ===== A printed or void cheque on the leaf =====

    private void QuickOpen_Click(object sender, RoutedEventArgs e)
    {
        if (QuickLeaf.Viewing is { } c) Main?.GoTo("cheques", c.Status == "VOID" ? "VOID" : "PRINTED");
    }

    private void QuickReprint_Click(object sender, RoutedEventArgs e)
    {
        if (QuickLeaf.Viewing is not { Status: "PRINTED" } c || !Perms.Check(Permissions.ChequeReprint, this)) return;
        var win = new ChequePreviewWindow(c, reprint: true) { Owner = Window.GetWindow(this) };
        win.ShowDialog();
        _ = RefreshAfterChangeAsync();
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
        if (_quickBusy || QuickLeaf.IsLocked) return;
        HideQuickMessages();
        QuickDoneText.Visibility = Visibility.Collapsed;

        if (!Perms.Check(Permissions.ChequeWrite, this)) return;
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
        if (Perms.AmountProblem(cents) is string limit) { ShowQuickError(limit); return; }

        var memo = QuickPapers.Memo;
        var number = QuickLeaf.ChosenNumber;
        var crossing = QuickLeaf.Crossing;
        var invoice = QuickPapers.InvoiceRef;
        var poNumber = QuickPapers.PoNumber;
        var plan = _quickPlan;
        long id;
        _quickBusy = true;
        try
        {
            var service = AppDb.Cheques();
            if (draft == null)
            {
                var bookId = book!.BookId;
                id = await Task.Run(() => service.CreateDraft(bookId, payee.Id, cents, date, invoice, memo, number, crossing, poNumber));
                _lastBookId = bookId;
                SaveQuickFiles(() => QuickPapers.SaveFiles(id));
            }
            else
            {
                // A draft looked at with the arrows: the same steps as the cheque window
                id = draft.Id;
                if (number is int n) service.ChangeNumber(id, n);        // first, so a number already in use stops the save
                service.UpdateDraft(id, payee.Id, cents, date);
                if (crossing != draft.Crossing) service.SetCrossing(id, crossing);
                QuickPapers.Memo = memo;
                SaveQuickFiles(() => QuickPapers.Apply(id));
            }
        }
        catch (InvalidOperationException ex) { ShowQuickError(ex.Message); return; }
        catch (ArgumentException ex) { ShowQuickError(ex.Message); return; }
        catch (Exception ex) { ShowQuickError("Could not save: " + ex.Message); return; }
        finally { _quickBusy = false; }

        await LinkPlanAsync(plan, id);
        await AfterSavedAsync(id, print);
    }

    // The cheque is saved already: a problem with the files must not lose it, so it is only told
    private void SaveQuickFiles(Action save)
    {
        try { save(); }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "The cheque was saved, but its invoice details or files could not be: " + ex.Message +
                            "\n\nOpen it again from Cheques › More › Invoice and files to try again.",
                            "Cheque saved", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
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

    // Back to a new cheque, show what was saved, and print it when asked
    private async Task AfterSavedAsync(long id, bool print)
    {
        var saved = AppDb.Cheques().Get(id);
        LoadQuickBooks();                                   // a new cheque again; the book's next number has moved on
        ClearQuickForm();
        ShowViewButtons();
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

        LoadQuickBooks();                                   // a new cheque again
        ShowViewButtons();
        if (AppDb.Cheques().Get(cheque.Id) is { } after && after.Status == "PRINTED")
        {
            QuickDoneText.Text = $"✓  Cheque No. {after.NumberText} to {after.PayeeText} for {Money.Currency} {after.AmountText} was printed.";
            QuickDoneText.Visibility = Visibility.Visible;
        }
        await RefreshAfterChangeAsync();
        QuickLeaf.FocusPayee();
    }
}
