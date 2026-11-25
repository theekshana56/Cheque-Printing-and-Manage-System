using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class ChequeEditWindow : Window
{
    private readonly ChequeService _service = AppDb.Cheques();
    private readonly ChequeRow? _existing;
    private List<Payee> _payees = new();

    public ChequeEditWindow(ChequeRow? existing)
    {
        InitializeComponent();
        _existing = existing;
        LoadPayees(null);

        if (existing == null)
        {
            HeadingText.Text = "Write cheque";
            DatePick.SelectedDate = DateTime.Today;

            var books = _service.OpenBooks();
            BookCombo.ItemsSource = books;
            if (books.Count == 0)
            {
                NoBooksNote.Visibility = Visibility.Visible;
                SaveButton.IsEnabled = false;
            }
            else
            {
                BookCombo.SelectedIndex = 0;
            }
        }
        else
        {
            HeadingText.Text = "Edit draft cheque";
            NumberText.Text = "Cheque No. " + existing.NumberText;
            BookPanel.Visibility = Visibility.Collapsed;
            InfoText.Text = existing.BankText;
            InfoText.Visibility = Visibility.Visible;

            PayeeCombo.SelectedItem = _payees.FirstOrDefault(p => p.Id == existing.PayeeId);
            if (existing.AmountCents is long c)
                AmountBox.Text = (c / 100m).ToString("0.00", CultureInfo.InvariantCulture);
            if (DateTime.TryParse(existing.ChequeDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                DatePick.SelectedDate = d;
        }

        UpdateWords();
        Loaded += (_, _) => PayeeCombo.Focus();
    }

    // Active payees, plus the cheque's own payee even if they were deactivated since
    private void LoadPayees(HashSet<long>? before)
    {
        _payees = AppDb.Payees().Search("", true)
                       .Where(p => p.IsActive || p.Id == _existing?.PayeeId)
                       .ToList();
        PayeeCombo.ItemsSource = _payees;

        if (before != null)
            PayeeCombo.SelectedItem = _payees.FirstOrDefault(p => !before.Contains(p.Id));   // the new one
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Book_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (BookCombo.SelectedItem is BookChoice b)
            NumberText.Text = "Cheque No. " + b.NextNumber.ToString("D6");
    }

    private void Amount_Changed(object sender, TextChangedEventArgs e) => UpdateWords();

    private void UpdateWords()
    {
        if (WordsText == null) return;

        var text = AmountBox.Text.Trim();
        if (Money.TryParseCents(text, out var cents))
            WordsText.Text = AmountInWords.English(cents);
        else
            WordsText.Text = text.Length == 0
                ? "Type the amount, for example 1,250.50"
                : "That is not a valid amount. Use numbers with up to 2 decimals, for example 1,250.50";
    }

    private void NewPayee_Click(object sender, RoutedEventArgs e)
    {
        var before = _payees.Select(p => p.Id).ToHashSet();
        var win = new PayeeEditWindow(null, AppDb.Payees()) { Owner = this };
        if (win.ShowDialog() == true) LoadPayees(before);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;

        if (PayeeCombo.SelectedItem is not Payee payee)
        {
            ShowError("Choose the payee from the list. If they are not there, click “+ New payee”.");
            return;
        }
        if (!Money.TryParseCents(AmountBox.Text, out var cents))
        {
            ShowError("Enter a valid amount greater than zero, for example 1,250.50.");
            return;
        }
        if (DatePick.SelectedDate is not DateTime date)
        {
            ShowError("Choose the cheque date.");
            return;
        }

        try
        {
            if (_existing == null)
            {
                if (BookCombo.SelectedItem is not BookChoice book)
                {
                    ShowError("Choose the cheque book.");
                    return;
                }
                _service.CreateDraft(book.BookId, payee.Id, cents, date);
            }
            else
            {
                _service.UpdateDraft(_existing.Id, payee.Id, cents, date);
            }
            DialogResult = true;
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}