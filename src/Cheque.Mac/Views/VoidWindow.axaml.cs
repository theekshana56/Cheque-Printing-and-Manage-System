using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Core;

namespace Cheque.Mac.Views;

// Voiding a cheque, or skipping a damaged blank leaf (the same window, like on Windows)
public partial class VoidWindow : Window
{
    private readonly Action<long?, string, string?> _apply;
    private readonly bool _needsBook;

    public bool Done { get; private set; }

    public VoidWindow() : this("Void cheque", "", null, (_, _, _) => { }, null) { }

    // apply(bookId, reasonCode, note) does the real work and throws InvalidOperationException on a problem
    public VoidWindow(string heading, string summary, string? warning, Action<long?, string, string?> apply,
                      IReadOnlyList<BookChoice>? books, string? presetReasonCode = null)
    {
        InitializeComponent();
        _apply = apply;
        Title = HeadingText.Text = heading;
        SummaryText.Text = summary;
        ConfirmButton.Content = books == null ? "Void cheque" : "Mark leaf as spoiled";
        ReasonCombo.ItemsSource = ChequeRules.VoidReasons;
        if (presetReasonCode != null) ReasonCombo.SelectedItem = ChequeRules.FindVoidReason(presetReasonCode);

        if (warning != null)
        {
            WarningText.Text = warning;
            WarningBorder.IsVisible = true;
        }
        if (books != null)
        {
            _needsBook = true;
            BookPanel.IsVisible = true;
            BookCombo.ItemsSource = books;
            BookCombo.SelectedIndex = 0;
        }
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Confirm_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        if (ReasonCombo.SelectedItem is not VoidReason reason) { ShowError("Please choose a reason."); return; }

        long? bookId = null;
        if (_needsBook)
        {
            if (BookCombo.SelectedItem is not BookChoice book) { ShowError("Please choose the cheque book."); return; }
            bookId = book.BookId;
        }

        var note = (NoteBox.Text ?? "").Trim();
        if (reason.Code == "OTHER" && note.Length == 0) { ShowError("Please describe the reason in the note."); return; }

        try
        {
            _apply(bookId, reason.Code, note.Length == 0 ? null : note);
            Done = true;
            Close();
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}
