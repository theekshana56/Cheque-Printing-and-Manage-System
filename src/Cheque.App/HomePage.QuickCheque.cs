using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

// The cheque form on the home page: this is a cheque printing program, so the person can write a cheque and
// print it as soon as they sign in. It saves exactly like the "Write cheque" window (same checks, same number,
// same activity log); "More options…" opens that window for the invoice, files and another cheque number.
public partial class HomePage
{
    private List<Payee> _quickPayees = new();
    private CalendarItem? _quickPlan;           // the planned payment this cheque is for (clicked on the left)
    private bool _quickBusy;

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
        if (QuickDate.SelectedDate == null) QuickDate.SelectedDate = DateTime.Today;
        LoadQuickBooks();
        LoadQuickPayees(null);
        UpdatePreview();
    }

    private void LoadQuickBooks()
    {
        try
        {
            var books = AppDb.Cheques().OpenBooks();
            QuickBook.ItemsSource = books;
            var none = books.Count == 0;
            QuickNoBooks.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
            QuickSaveButton.IsEnabled = !none;
            QuickPrintButton.IsEnabled = !none;
            if (none) { QuickNumber.Text = "No. –"; return; }
            QuickBook.SelectedItem = books.FirstOrDefault(b => b.BookId == _lastBookId) ?? books[0];
        }
        catch (Exception ex) { ShowQuickError("The cheque books could not be read: " + ex.Message); }
    }

    // Active payees; after "+ New payee" the new one is chosen
    private void LoadQuickPayees(HashSet<long>? before)
    {
        try
        {
            _quickPayees = AppDb.Payees().Search("", true).Where(p => p.IsActive).ToList();
            QuickPayee.ItemsSource = _quickPayees;
            if (before != null)
                QuickPayee.SelectedItem = _quickPayees.FirstOrDefault(p => !before.Contains(p.Id));
        }
        catch (Exception ex) { ShowQuickError("The payees could not be read: " + ex.Message); }
    }

    // ===== The amount in words and figures follows the form =====

    private void QuickBook_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (QuickBook.SelectedItem is BookChoice b)
        {
            QuickNumber.Text = "No. " + b.NextNumber.ToString("D6", CultureInfo.InvariantCulture);
        }
        HideQuickMessages();
    }

    private void QuickPayee_TextChanged(object sender, TextChangedEventArgs e) { UpdatePreview(); HideQuickMessages(); }
    private void QuickPayee_Changed(object sender, SelectionChangedEventArgs e) => UpdatePreview();
    private void QuickDate_Changed(object? sender, SelectionChangedEventArgs e) => UpdatePreview();
    private void QuickAmount_Changed(object sender, TextChangedEventArgs e) { UpdatePreview(); HideQuickMessages(); }

    // Enter in the amount box: the main button (print when allowed, otherwise save)
    private void QuickAmount_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (QuickPrintButton.Visibility == Visibility.Visible) QuickPrint_Click(sender, e);
        else QuickSave_Click(sender, e);
    }

    private void UpdatePreview()
    {
        if (PreviewWords == null) return;
        var text = QuickAmount.Text.Trim();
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

    private void Due_Click(object sender, MouseButtonEventArgs e)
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
        if (item.BankAccountId is long account &&
            QuickBook.Items.OfType<BookChoice>().FirstOrDefault(b => b.BankAccountId == account) is BookChoice book)
            QuickBook.SelectedItem = book;
        QuickPayee.SelectedItem = _quickPayees.FirstOrDefault(p => p.Id == item.PayeeId);
        if (QuickPayee.SelectedItem == null) QuickPayee.Text = item.PayeeName;
        QuickAmount.Text = item.AmountCents > 0
            ? (item.AmountCents / 100m).ToString("0.00", CultureInfo.InvariantCulture) : "";
        QuickDate.SelectedDate = item.Date < DateTime.Today ? DateTime.Today : item.Date;
        QuickMemo.Text = item.Note ?? "";

        QuickPlanText.Text = $"For the planned payment to {item.PayeeName} of {item.Date:d MMM yyyy}";
        QuickPlanBar.Visibility = Visibility.Visible;
        UpdatePreview();
        QuickAmount.Focus();
        QuickAmount.CaretIndex = QuickAmount.Text.Length;
    }

    private void QuickClear_Click(object sender, RoutedEventArgs e) => ClearQuickForm();

    private void ClearQuickForm()
    {
        _quickPlan = null;
        QuickPlanBar.Visibility = Visibility.Collapsed;
        QuickPayee.SelectedItem = null;
        QuickPayee.Text = "";
        QuickAmount.Text = "";
        QuickMemo.Text = "";
        QuickDate.SelectedDate = DateTime.Today;
        UpdatePreview();
    }

    private void QuickNewPayee_Click(object sender, RoutedEventArgs e)
    {
        var before = _quickPayees.Select(p => p.Id).ToHashSet();
        var win = new PayeeEditWindow(null, AppDb.Payees()) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) { LoadQuickPayees(before); UpdatePreview(); }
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

    // The payee chosen, or typed exactly as saved
    private Payee? ChosenPayee()
    {
        if (QuickPayee.SelectedItem is Payee p) return p;
        var typed = QuickPayee.Text?.Trim() ?? "";
        return typed.Length == 0 ? null
            : _quickPayees.FirstOrDefault(x => string.Equals(x.Name.Trim(), typed, StringComparison.OrdinalIgnoreCase));
    }

    private void QuickSave_Click(object sender, RoutedEventArgs e) => _ = SaveQuickAsync(print: false);
    private void QuickPrint_Click(object sender, RoutedEventArgs e) => _ = SaveQuickAsync(print: true);

    private async Task SaveQuickAsync(bool print)
    {
        if (_quickBusy) return;
        HideQuickMessages();
        QuickDoneText.Visibility = Visibility.Collapsed;

        if (!Perms.Check(Permissions.ChequeWrite, this)) return;
        if (QuickBook.SelectedItem is not BookChoice book) { ShowQuickError("Choose the cheque book."); return; }
        if (ChosenPayee() is not Payee payee)
        {
            ShowQuickError("Choose the payee from the list. If they are not there, click “+ New payee”.");
            QuickPayee.Focus();
            return;
        }
        if (!Money.TryParseCents(QuickAmount.Text, out var cents) || cents <= 0)
        {
            ShowQuickError("Enter a valid amount greater than zero, for example 1,250.50.");
            QuickAmount.Focus();
            return;
        }
        if (QuickDate.SelectedDate is not DateTime date) { ShowQuickError("Choose the cheque date."); return; }
        if (Perms.AmountProblem(cents) is string limit) { ShowQuickError(limit); return; }

        var memo = string.IsNullOrWhiteSpace(QuickMemo.Text) ? null : QuickMemo.Text.Trim();
        var plan = _quickPlan;
        long id;
        _quickBusy = true;
        try
        {
            id = await Task.Run(() => AppDb.Cheques().CreateDraft(book.BookId, payee.Id, cents, date, null, memo));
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
        try { await Task.Run(() => AppDb.Calendar().MarkWritten(planId, plan.Date, chequeId)); }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "The cheque was saved, but the planned payment could not be updated: " + ex.Message,
                            "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Empty the form for the next cheque, show what was saved, and print it when asked
    private async Task AfterSavedAsync(long id, bool print)
    {
        var saved = AppDb.Cheques().Get(id);
        ClearQuickForm();
        LoadQuickBooks();                                   // the book's next number has moved on
        if (saved != null)
        {
            QuickDoneText.Text = $"✓  Cheque No. {saved.NumberText} to {saved.PayeeText} for {Money.Currency} {saved.AmountText} " +
                                 (print ? "was saved." : "was saved as a draft. Print it from Cheques or “Print drafts”.");
            QuickDoneText.Visibility = Visibility.Visible;
        }
        await RefreshAfterChangeAsync();
        if (print && saved is { Status: "DRAFT" }) await PrintAsync(saved);
        else QuickPayee.Focus();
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
        QuickPayee.Focus();
    }

    // "More options…": the full cheque window, starting with what is typed here
    private void QuickMore_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.ChequeWrite, this)) return;
        var prefill = new ChequePrefill
        {
            PayeeId = ChosenPayee()?.Id ?? 0,
            AmountCents = Money.TryParseCents(QuickAmount.Text, out var c) ? c : 0,
            Date = QuickDate.SelectedDate ?? DateTime.Today,
            BankAccountId = (QuickBook.SelectedItem as BookChoice)?.BankAccountId,
            Memo = string.IsNullOrWhiteSpace(QuickMemo.Text) ? null : QuickMemo.Text.Trim()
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
