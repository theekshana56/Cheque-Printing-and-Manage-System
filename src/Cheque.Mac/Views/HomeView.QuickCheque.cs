using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac.Views;

// The cheque form on the home page (the same as Windows): this is a cheque printing program, so the person can
// write a cheque and print it as soon as they sign in. It saves exactly like the "Write cheque" window; "More
// options…" opens that window for the invoice, files and another cheque number.
public partial class HomeView
{
    private List<Payee> _quickPayees = new();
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
        QuickDate.SelectedDate ??= DateTime.Today;
        LoadQuickBooks();
        LoadQuickPayees(null);
        UpdatePreview();
    }

    private void LoadQuickBooks()
    {
        try
        {
            var books = Db.Cheques().OpenBooks();
            QuickBook.ItemsSource = books;
            var none = books.Count == 0;
            QuickNoBooks.IsVisible = none;
            QuickSaveButton.IsEnabled = !none;
            QuickPrintButton.IsEnabled = !none;
            if (none) { QuickNumber.Text = "No. –"; return; }
            QuickBook.SelectedItem = books.FirstOrDefault(b => b.BookId == _lastBookId) ?? books[0];
        }
        catch (Exception ex) { ShowQuickError("The cheque books could not be read: " + ex.Message); }
    }

    // Active payees; after "+ New" the new one is chosen
    private void LoadQuickPayees(HashSet<long>? before)
    {
        try
        {
            _quickPayees = Db.Payees().Search("", true).Where(p => p.IsActive).ToList();
            QuickPayee.ItemsSource = _quickPayees;
            QuickPayee.ValueMemberBinding = new Avalonia.Data.Binding(nameof(Payee.Name));
            QuickPayee.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Payee>((p, _) => new TextBlock { Text = p?.Name });
            if (before != null) QuickPayee.SelectedItem = _quickPayees.FirstOrDefault(p => !before.Contains(p.Id));
        }
        catch (Exception ex) { ShowQuickError("The payees could not be read: " + ex.Message); }
    }

    // ===== The amount in words and figures follows the form =====

    private void QuickBook_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (QuickBook.SelectedItem is BookChoice b)
        {
            QuickNumber.Text = "No. " + b.NextNumber.ToString("D6", CultureInfo.InvariantCulture);
        }
        HideQuickError();
    }

    private void QuickPayee_TextChanged(object? sender, TextChangedEventArgs e) { UpdatePreview(); HideQuickError(); }
    private void QuickPayee_Changed(object? sender, SelectionChangedEventArgs e) => UpdatePreview();
    private void QuickDate_Changed(object? sender, SelectionChangedEventArgs e) => UpdatePreview();
    private void QuickAmount_Changed(object? sender, TextChangedEventArgs e) { UpdatePreview(); HideQuickError(); }

    // Enter in the amount box: the main button (print when allowed, otherwise save)
    private void QuickAmount_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        _ = SaveQuickAsync(print: QuickPrintButton.IsVisible);
    }

    private void UpdatePreview()
    {
        if (PreviewWords == null || QuickPayee == null || QuickAmount == null || QuickDate == null) return;
        var text = (QuickAmount.Text ?? "").Trim();
        if (Money.TryParseCents(text, out var cents))
        {
            PreviewWords.Text = AmountInWords.English(cents);
            PreviewFigure.Text = $"{Money.Currency} {Money.Format(cents)}";
        }
        else
        {
            PreviewWords.Text = text.Length == 0
                ? "Type the amount, for example 1,250.50"
                : "That is not a valid amount. Use numbers with up to 2 decimals, for example 1,250.50";
            PreviewFigure.Text = "—";
        }
    }

    // ===== A payment on the left fills the form =====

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
        if (item.BankAccountId is long account &&
            (QuickBook.ItemsSource as IEnumerable<BookChoice>)?.FirstOrDefault(b => b.BankAccountId == account) is BookChoice book)
            QuickBook.SelectedItem = book;
        var payee = _quickPayees.FirstOrDefault(p => p.Id == item.PayeeId);
        QuickPayee.SelectedItem = payee;
        if (payee == null) QuickPayee.Text = item.PayeeName;
        QuickAmount.Text = item.AmountCents > 0 ? (item.AmountCents / 100m).ToString("0.00", CultureInfo.InvariantCulture) : "";
        QuickDate.SelectedDate = item.Date < DateTime.Today ? DateTime.Today : item.Date;
        QuickMemo.Text = item.Note ?? "";

        QuickPlanText.Text = $"For the planned payment to {item.PayeeName} of {item.Date.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}";
        QuickPlanBar.IsVisible = true;
        UpdatePreview();
        QuickAmount.Focus();
    }

    private void QuickClear_Click(object? sender, RoutedEventArgs e) => ClearQuickForm();

    private void ClearQuickForm()
    {
        _quickPlan = null;
        QuickPlanBar.IsVisible = false;
        QuickPayee.SelectedItem = null;
        QuickPayee.Text = "";
        QuickAmount.Text = "";
        QuickMemo.Text = "";
        QuickDate.SelectedDate = DateTime.Today;
        UpdatePreview();
    }

    private async void QuickNewPayee_Click(object? sender, RoutedEventArgs e)
    {
        if (OwnerWindow is not Window owner) return;
        var before = _quickPayees.Select(p => p.Id).ToHashSet();
        var win = new PayeeEditWindow(null);
        await win.ShowDialog(owner);
        if (win.Saved) { LoadQuickPayees(before); UpdatePreview(); }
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

    // The payee chosen, or typed exactly as saved
    private Payee? ChosenPayee()
        => QuickPayee.SelectedItem as Payee
           ?? _quickPayees.FirstOrDefault(p => string.Equals(p.Name.Trim(), (QuickPayee.Text ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    private void QuickSave_Click(object? sender, RoutedEventArgs e) => _ = SaveQuickAsync(print: false);
    private void QuickPrint_Click(object? sender, RoutedEventArgs e) => _ = SaveQuickAsync(print: true);

    private async Task SaveQuickAsync(bool print)
    {
        if (_quickBusy) return;
        HideQuickError();
        QuickDoneText.IsVisible = false;

        if (!Perms.Allowed(Permissions.ChequeWrite, OwnerWindow)) return;
        if (QuickBook.SelectedItem is not BookChoice book) { ShowQuickError("Choose the cheque book."); return; }
        if (ChosenPayee() is not Payee payee)
        {
            ShowQuickError("Choose the payee from the list. If they are not there, click “+ New”.");
            QuickPayee.Focus();
            return;
        }
        if (!Money.TryParseCents(QuickAmount.Text ?? "", out var cents) || cents <= 0)
        {
            ShowQuickError("Enter a valid amount greater than zero, for example 1,250.50.");
            QuickAmount.Focus();
            return;
        }
        if (QuickDate.SelectedDate is not DateTime date) { ShowQuickError("Choose the cheque date."); return; }
        if (!Session.IsAdmin && Session.Access.AmountProblem(cents) is string limit) { ShowQuickError(limit); return; }

        var memo = string.IsNullOrWhiteSpace(QuickMemo.Text) ? null : QuickMemo.Text.Trim();
        var plan = _quickPlan;
        long id;
        _quickBusy = true;
        try
        {
            id = await Task.Run(() => Db.Cheques().CreateDraft(book.BookId, payee.Id, cents, date, null, memo));
        }
        catch (InvalidOperationException ex) { ShowQuickError(ex.Message); return; }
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

    // Empty the form for the next cheque, show what was saved, and print it when asked
    private async Task AfterSavedAsync(long id, bool print)
    {
        var saved = Db.Cheques().Get(id);
        ClearQuickForm();
        LoadQuickBooks();                                   // the book's next number has moved on
        if (saved != null)
        {
            QuickDoneText.Text = $"✓  Cheque No. {saved.NumberText} to {saved.PayeeText} for {Money.Currency} {saved.AmountText} " +
                                 (print ? "was saved." : "was saved as a draft. Print it from Cheques or “Drafts waiting to print”.");
            QuickDoneText.IsVisible = true;
        }
        await RefreshAfterChangeAsync();
        if (print && saved is { Status: "DRAFT" }) await PrintAsync(saved);
        else QuickPayee.Focus();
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
        QuickPayee.Focus();
    }

    // "More options…": the full cheque window, starting with what is typed here
    private async void QuickMore_Click(object? sender, RoutedEventArgs e)
    {
        if (OwnerWindow is not Window owner || !Perms.Allowed(Permissions.ChequeWrite, owner)) return;
        var prefill = new ChequePrefill
        {
            PayeeId = ChosenPayee()?.Id ?? 0,
            AmountCents = Money.TryParseCents(QuickAmount.Text ?? "", out var c) ? c : 0,
            Date = QuickDate.SelectedDate ?? DateTime.Today,
            BankAccountId = (QuickBook.SelectedItem as BookChoice)?.BankAccountId,
            Memo = string.IsNullOrWhiteSpace(QuickMemo.Text) ? null : QuickMemo.Text.Trim()
        };
        var plan = _quickPlan;
        var win = new ChequeEditWindow(null, prefill);
        await win.ShowDialog(owner);
        if (!win.Saved || win.SavedChequeId is not long id) return;
        await LinkPlanAsync(plan, id);
        await AfterSavedAsync(id, win.PrintAfterSave);
    }
}
