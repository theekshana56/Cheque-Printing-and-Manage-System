using System;
using System.Linq;
using System.Windows;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

// Writing or editing one cheque, on a picture of the cheque leaf. The invoice number and files are under it.
public partial class ChequeEditWindow : Window
{
    private readonly ChequeService _service = AppDb.Cheques();
    private readonly ChequeRow? _existing;
    private readonly ChequePrefill? _prefill;
    private bool _savedAny;                    // "Save and new" saved at least one cheque

    // The Admin can give the cheque another free number of the book (like an invoice number in QuickBooks)
    private readonly bool _canChangeNumber = Session.Role == "admin";

    // Set when the person chose "Save and print"; SavedChequeId is the cheque that was saved (the last one)
    public bool PrintAfterSave { get; private set; }
    public long? SavedChequeId { get; private set; }

    // prefill: a new cheque that starts with these details (from a planned payment in the calendar)
    public ChequeEditWindow(ChequeRow? existing, ChequePrefill? prefill = null)
    {
        InitializeComponent();
        _existing = existing;
        _prefill = prefill;
        Papers.ShowError = ShowError;
        Papers.ShowMemo = false;                 // the memo is written on the leaf
        Papers.Load(existing, prefill);
        Leaf.Changed += () => ErrorBanner.Visibility = Visibility.Collapsed;
        // Enter in the amount box: the main button
        Leaf.EnterPressed += () =>
        {
            if (SavePrintButton.Visibility == Visibility.Visible) SavePrint_Click(this, new RoutedEventArgs());
            else Save_Click(this, new RoutedEventArgs());
        };

        if (existing == null)
        {
            HeadingText.Text = "Write cheque";
            var books = _service.OpenBooks();
            Leaf.LoadNew(books, null, _canChangeNumber);
            if (books.Count == 0) SaveButton.IsEnabled = SaveNewButton.IsEnabled = SavePrintButton.IsEnabled = false;
            if (prefill != null)
                Leaf.Prefill(prefill.BankAccountId, prefill.PayeeId, null, prefill.AmountCents, prefill.Date, prefill.Memo);
            // "Save and new" only for a plain new cheque (one from a plan goes back to the plan when saved)
            SaveNewButton.Visibility = prefill == null ? Visibility.Visible : Visibility.Collapsed;
            if (!string.IsNullOrWhiteSpace(prefill?.InvoiceRef)) PapersExpander.IsExpanded = true;
        }
        else
        {
            HeadingText.Text = "Edit draft cheque";
            Leaf.LoadExisting(existing, _canChangeNumber && existing.PrintSentAt == null);
            SaveNewButton.Visibility = Visibility.Collapsed;
            ClearButton.Visibility = Visibility.Collapsed;
            if (!string.IsNullOrWhiteSpace(existing.InvoiceRef) || existing.AttachmentCount > 0) PapersExpander.IsExpanded = true;
        }

        // A role that may write but not print saves drafts only
        if (!Perms.Can(Permissions.ChequePrint)) SavePrintButton.Visibility = Visibility.Collapsed;

        // With the payee already chosen (from Find or a plan), start at the amount
        Loaded += (_, _) =>
        {
            if (existing == null && prefill != null && prefill.PayeeId != 0 && prefill.AmountCents == 0) Leaf.FocusAmount();
            else Leaf.FocusPayee();
        };
    }

    private void ShowError(string message)
    {
        SavedText.Visibility = Visibility.Collapsed;
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Leaf.Clear();
        Leaf.Date = DateTime.Today;
        Papers.Load(null);
        ErrorBanner.Visibility = Visibility.Collapsed;
        Leaf.FocusPayee();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        // Cheques saved with "Save and new" are kept: the list behind is loaded again
        if (_savedAny) DialogResult = true;
    }

    private void SavePrint_Click(object sender, RoutedEventArgs e)
    {
        PrintAfterSave = true;
        if (!SaveCheque()) { PrintAfterSave = false; return; }    // not saved (a message is shown): nothing to print
        DialogResult = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (SaveCheque()) DialogResult = true;
    }

    // Saves this one as a draft and starts the next, in the same book
    private void SaveNew_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveCheque()) return;
        _savedAny = true;
        var saved = SavedChequeId is long id ? _service.Get(id) : null;
        Leaf.RefreshBooks(_service.OpenBooks());
        Leaf.Clear();
        Papers.Load(null);
        PapersExpander.IsExpanded = false;
        if (saved != null)
        {
            SavedText.Text = $"✓  Cheque No. {saved.NumberText} to {saved.PayeeText} for {Money.Currency} {saved.AmountText} was saved as a draft. " +
                             "Write the next one.";
            SavedText.Visibility = Visibility.Visible;
        }
        Leaf.FocusPayee();
    }

    // The cheque is saved already: a problem with the files must not lose it, so it is only told
    private void SaveFiles(Action save)
    {
        try { save(); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "The cheque was saved, but its invoice details or files could not be: " + ex.Message +
                            "\n\nOpen it again from Cheques › More › Invoice and files to try again.",
                            "Cheque saved", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool SaveCheque()
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        SavedText.Visibility = Visibility.Collapsed;

        if (Leaf.NumberProblem() is string numberProblem) { ShowError(numberProblem); return false; }
        if (Leaf.Date is not DateTime date) { ShowError("Type the cheque date (day, month and year)."); return false; }
        if (Leaf.ChosenPayee() is not Payee payee)
        {
            ShowError("Choose the payee from the list. If they are not there, choose “+ Add new payee…” at the top of the list.");
            Leaf.FocusPayee();
            return false;
        }
        if (!Leaf.TryAmount(out var cents))
        {
            ShowError("Enter a valid amount greater than zero, for example 1,250.50.");
            Leaf.FocusAmount();
            return false;
        }
        if (Perms.AmountProblem(cents) is string limit) { ShowError(limit); return false; }

        Papers.Memo = Leaf.Memo;                  // the memo written on the leaf
        try
        {
            if (_existing == null)
            {
                if (Leaf.Book is not BookChoice book) { ShowError("Choose the bank account and cheque book."); return false; }
                SavedChequeId = _service.CreateDraft(book.BookId, payee.Id, cents, date, Papers.InvoiceRef, Leaf.Memo,
                                                     Leaf.ChosenNumber, Leaf.Crossing, Papers.PoNumber);
                var id = SavedChequeId.Value;
                SaveFiles(() => Papers.SaveFiles(id));
            }
            else
            {
                if (Leaf.ChosenNumber is int number)
                    _service.ChangeNumber(_existing.Id, number);      // first, so a number already in use stops the save
                _service.UpdateDraft(_existing.Id, payee.Id, cents, date);
                if (Leaf.Crossing != _existing.Crossing) _service.SetCrossing(_existing.Id, Leaf.Crossing);
                SavedChequeId = _existing.Id;
                SaveFiles(() => Papers.Apply(_existing.Id));
            }
            return true;
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (ArgumentException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
        return false;
    }
}
