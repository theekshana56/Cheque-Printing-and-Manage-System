using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac.Views;

// Writing a new cheque, or changing a draft, on a picture of the cheque leaf (the same as Windows)
public partial class ChequeEditWindow : Window
{
    private readonly ChequeService _service = Db.Cheques();
    private readonly ChequeRow? _existing;

    // The Admin can give the cheque another free number of the book (like an invoice number in QuickBooks)
    private readonly bool _canChangeNumber = Session.IsAdmin;

    public bool Saved { get; private set; }
    public long? SavedChequeId { get; private set; }
    public bool PrintAfterSave { get; private set; }

    // The cheque is saved already: a problem with the files must not lose it, so the list says so afterwards
    public string? FilesProblem { get; private set; }

    public ChequeEditWindow() : this(null) { }

    public ChequeEditWindow(ChequeRow? existing, ChequePrefill? prefill = null)
    {
        InitializeComponent();
        _existing = existing;
        Papers.ShowError = ShowError;
        Papers.ShowMemo = false;                 // the memo is written on the leaf
        Papers.Load(existing, prefill);
        Leaf.Changed += () => ErrorBanner.IsVisible = false;
        Leaf.EnterPressed += () => { if (SavePrintButton.IsVisible) SavePrint_Click(this, new RoutedEventArgs()); else Save_Click(this, new RoutedEventArgs()); };

        if (existing == null)
        {
            var books = _service.OpenBooks();
            Leaf.LoadNew(books, null, _canChangeNumber);
            if (books.Count == 0) SaveButton.IsEnabled = SaveNewButton.IsEnabled = SavePrintButton.IsEnabled = false;
            if (prefill != null)
                Leaf.Prefill(prefill.BankAccountId, prefill.PayeeId, null, prefill.AmountCents, prefill.Date, prefill.Memo);
            SaveNewButton.IsVisible = prefill == null;
            if (!string.IsNullOrWhiteSpace(prefill?.InvoiceRef)) PapersExpander.IsExpanded = true;
        }
        else
        {
            Title = HeadingText.Text = "Edit draft cheque";
            Leaf.LoadExisting(existing, _canChangeNumber && existing.PrintSentAt == null);
            SaveNewButton.IsVisible = false;
            ClearButton.IsVisible = false;
            if (!string.IsNullOrWhiteSpace(existing.InvoiceRef) || existing.AttachmentCount > 0) PapersExpander.IsExpanded = true;
        }
        if (!Perms.Can(Permissions.ChequePrint)) SavePrintButton.IsVisible = false;

        Opened += (_, _) =>
        {
            if (existing == null && prefill != null && prefill.PayeeId != 0 && prefill.AmountCents == 0) Leaf.FocusAmount();
            else Leaf.FocusPayee();
        };
    }

    private void ShowError(string message)
    {
        SavedText.IsVisible = false;
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void Clear_Click(object? sender, RoutedEventArgs e)
    {
        Leaf.Clear();
        Leaf.Date = DateTime.Today;
        Papers.Load(null);
        ErrorBanner.IsVisible = false;
        Leaf.FocusPayee();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void SavePrint_Click(object? sender, RoutedEventArgs e)
    {
        PrintAfterSave = true;
        if (!SaveCheque()) { PrintAfterSave = false; return; }
        Close();
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (SaveCheque()) Close();
    }

    // Saves this one as a draft and starts the next, in the same book (Saved stays true for the list behind)
    private void SaveNew_Click(object? sender, RoutedEventArgs e)
    {
        if (!SaveCheque()) return;
        var saved = SavedChequeId is long id ? _service.Get(id) : null;
        Leaf.RefreshBooks(_service.OpenBooks());
        Leaf.Clear();
        Papers.Load(null);
        PapersExpander.IsExpanded = false;
        if (saved != null)
        {
            SavedText.Text = $"✓  Cheque No. {saved.NumberText} to {saved.PayeeText} for {Money.Currency} {saved.AmountText} was saved as a draft. " +
                             "Write the next one.";
            SavedText.IsVisible = true;
        }
        Leaf.FocusPayee();
    }

    private static string? TrySave(Action save)
    {
        try { save(); return null; }
        catch (Exception ex) { return ex.Message; }
    }

    private bool SaveCheque()
    {
        ErrorBanner.IsVisible = false;
        SavedText.IsVisible = false;

        if (Leaf.NumberProblem() is string numberProblem) { ShowError(numberProblem); return false; }
        if (Leaf.Date is not DateTime date) { ShowError("Type the cheque date (day, month and year)."); return false; }
        if (Leaf.ChosenPayee() is not Payee payee)
        {
            ShowError("Choose the payee from the list. If they are not there, choose \"+ Add new payee…\" at the top of the list.");
            Leaf.FocusPayee();
            return false;
        }
        if (!Leaf.TryAmount(out var cents))
        {
            ShowError("Enter a valid amount greater than zero, for example 1,250.50.");
            Leaf.FocusAmount();
            return false;
        }
        if (!Session.IsAdmin && Session.Access.AmountProblem(cents) is string limit) { ShowError(limit); return false; }

        Papers.Memo = Leaf.Memo;                  // the memo written on the leaf
        try
        {
            if (_existing == null)
            {
                if (Leaf.Book is not BookChoice book) { ShowError("Choose the bank account and cheque book."); return false; }
                SavedChequeId = _service.CreateDraft(book.BookId, payee.Id, cents, date, Papers.InvoiceRef, Leaf.Memo,
                                                     Leaf.ChosenNumber, Leaf.Crossing);
                Saved = true;
                var id = SavedChequeId.Value;
                FilesProblem = TrySave(() => Papers.SaveFiles(id));
            }
            else
            {
                if (Leaf.ChosenNumber is int number)
                    _service.ChangeNumber(_existing.Id, number);      // first, so a number already in use stops the save
                _service.UpdateDraft(_existing.Id, payee.Id, cents, date);
                if (Leaf.Crossing != _existing.Crossing) _service.SetCrossing(_existing.Id, Leaf.Crossing);
                SavedChequeId = _existing.Id;
                Saved = true;
                FilesProblem = TrySave(() => Papers.Apply(_existing.Id));
            }
            return true;
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (ArgumentException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
        return false;
    }
}
