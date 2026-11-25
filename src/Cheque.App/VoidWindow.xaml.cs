using System;
using System.Collections.Generic;
using System.Windows;
using Cheque.Core;

namespace Cheque.App;

public partial class VoidWindow : Window
{
    private readonly Action<long?, string, string?> _apply;
    private readonly bool _needsBook;

    // apply(bookId, reasonCode, note) does the real work and throws InvalidOperationException on a problem
    public VoidWindow(string heading, string summary, string? warning,
                  Action<long?, string, string?> apply, IReadOnlyList<BookChoice>? books,
                  string? presetReasonCode = null)
    {
        InitializeComponent();
        _apply = apply;

        Title = heading;
        HeadingText.Text = heading;
        SummaryText.Text = summary;
        ConfirmButton.Content = books == null ? "Void cheque" : "Mark leaf as spoiled";
        ReasonCombo.ItemsSource = ChequeRules.VoidReasons;
        if (presetReasonCode != null) ReasonCombo.SelectedItem = ChequeRules.FindVoidReason(presetReasonCode);

        if (warning != null)
        {
            WarningText.Text = warning;
            WarningBorder.Visibility = Visibility.Visible;
        }

        if (books != null)
        {
            _needsBook = true;
            BookPanel.Visibility = Visibility.Visible;
            BookCombo.ItemsSource = books;
            BookCombo.SelectedIndex = 0;
        }
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;

        if (ReasonCombo.SelectedItem is not VoidReason reason)
        {
            ShowError("Please choose a reason.");
            return;
        }

        long? bookId = null;
        if (_needsBook)
        {
            if (BookCombo.SelectedItem is not BookChoice book)
            {
                ShowError("Please choose the cheque book.");
                return;
            }
            bookId = book.BookId;
        }

        try
        {
            _apply(bookId, reason.Code, NoteBox.Text);
            DialogResult = true;
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}