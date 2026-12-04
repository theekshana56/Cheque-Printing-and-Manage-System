using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

// A blank leaf from one of the books was given out and filled in by hand. The details are read from the photo the
// client sent (or typed), checked by the person, and saved as an issued cheque with the photo attached.
public partial class HandwrittenChequeWindow : Window
{
    private const int ReadSide = 2000;          // pixels: enough to read, small enough to send quickly
    private readonly ChequeService _service = AppDb.Cheques();
    private List<Payee> _payees = new();
    private string? _photoPath;
    private int _turns;
    private byte[]? _photo;                     // the photo as it is shown (smaller, turned the right way up)

    public long? SavedChequeId { get; private set; }

    public HandwrittenChequeWindow()
    {
        InitializeComponent();
        LoadPayees(null);
        DatePick.SelectedDate = DateTime.Today;
        var books = _service.OpenBooks();
        BookCombo.ItemsSource = books;
        if (books.Count > 0) BookCombo.SelectedIndex = 0;
        else ShowError("There is no cheque book with unused numbers. Add the cheque book first (Bank accounts › Cheque books).");
        UpdateWords();
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void LoadPayees(HashSet<long>? before)
    {
        _payees = AppDb.Payees().Search("", false).Where(p => p.IsActive).ToList();
        PayeeCombo.ItemsSource = _payees;
        if (before != null) PayeeCombo.SelectedItem = _payees.FirstOrDefault(p => !before.Contains(p.Id));
    }

    // ===== The photo =====

    private void ChoosePhoto_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose the photo of the cheque",
            Filter = "Pictures (JPG, PNG)|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff"
        };
        if (dialog.ShowDialog(this) != true) return;
        _photoPath = dialog.FileName;
        _turns = 0;
        ShowPhoto();
    }

    private void Turn_Click(object sender, RoutedEventArgs e)
    {
        if (_photoPath == null) return;
        _turns = (_turns + 1) % 4;
        ShowPhoto();
    }

    private void ShowPhoto()
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        try
        {
            _photo = ChequePhoto.Jpeg(_photoPath!, ReadSide, _turns);
            PhotoImage.Source = ChequePhoto.Show(_photo);
            NoPhotoText.Visibility = Visibility.Collapsed;
            TurnButton.IsEnabled = ReadButton.IsEnabled = true;
            ReadStatus.Text = "If the photo is on its side, click Turn 90° before reading it.";
        }
        catch (Exception)
        {
            _photo = null;
            PhotoImage.Source = null;
            NoPhotoText.Visibility = Visibility.Visible;
            TurnButton.IsEnabled = ReadButton.IsEnabled = false;
            ShowError("That file could not be opened as a picture. Use a JPG or PNG photo.");
        }
    }

    // AI online when the Admin turned it on; otherwise (or if it fails) the text recognition built into Windows
    private async void Read_Click(object sender, RoutedEventArgs e)
    {
        if (_photo == null) return;
        ErrorBanner.Visibility = Visibility.Collapsed;
        ReadButton.IsEnabled = false;
        ReadStatus.Text = "Reading the photo…";
        var photo = _photo;
        try
        {
            ChequeReading? reading = null;
            string how;
            string? aiProblem = null;

            var ai = AppDb.PhotoReading();
            var (key, model) = await Task.Run(() => (ai.ApiKey(), ai.Details().Model));
            if (key != null)
            {
                try { reading = await ChequePhotoAi.ReadAsync(key, photo, "image/jpeg", model); }
                catch (InvalidOperationException ex) { aiProblem = ex.Message; }
            }

            if (reading != null) how = $"Read by {ChequePhotoAi.ProviderName(key!)}.";
            else
            {
                var text = await ChequeOcr.ReadTextAsync(photo);
                reading = ChequeTextParser.Parse(text);
                how = (aiProblem != null ? aiProblem + " Read offline instead. " : "Read offline. ") +
                      (text == null ? "Windows could not read this photo." : "");
            }

            var found = Fill(reading);
            ReadStatus.Text = how + " " + (found.Length == 0
                ? "Nothing could be read clearly: type the details from the photo."
                : $"Found {found}. Check every detail against the photo, and type what is missing.");
        }
        catch (Exception ex) { ReadStatus.Text = "Could not read the photo: " + ex.Message + " Type the details from the photo."; }
        finally { ReadButton.IsEnabled = _photo != null; }
    }

    // Puts what was read into the boxes (leaving the boxes alone for anything not read)
    private string Fill(ChequeReading r)
    {
        if (r.Number is int n)
        {
            NumberBox.Text = n.ToString("D6");
            // The book that holds this leaf, when it is not the one chosen
            if (BookCombo.SelectedItem is BookChoice chosen && _service.NumberProblem(chosen.BookId, n)?.Contains("not in this cheque book") == true)
            {
                var other = BookCombo.Items.OfType<BookChoice>()
                    .FirstOrDefault(b => _service.NumberProblem(b.BookId, n)?.Contains("not in this cheque book") != true);
                if (other != null) BookCombo.SelectedItem = other;
            }
        }
        if (r.AmountCents is long cents) AmountBox.Text = (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture);
        if (r.Date is DateTime d) DatePick.SelectedDate = d;
        if (r.Payee is { } name)
        {
            var match = _payees.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                     ?? _payees.FirstOrDefault(p => p.Name.Contains(name, StringComparison.OrdinalIgnoreCase)
                                                 || name.Contains(p.Name, StringComparison.OrdinalIgnoreCase));
            if (match != null) PayeeCombo.SelectedItem = match;
            else
            {
                PayeeCombo.SelectedItem = null;
                PayeeCombo.Text = name;
            }
        }
        return r.FoundText;
    }

    // ===== The details =====

    private void Book_Changed(object sender, SelectionChangedEventArgs e) => CheckNumber();
    private void Number_Changed(object sender, TextChangedEventArgs e) => CheckNumber();

    private int? TypedNumber()
        => int.TryParse(NumberBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    private void CheckNumber()
    {
        if (NumberHint == null) return;
        if (BookCombo.SelectedItem is not BookChoice book) { NumberHint.Text = ""; return; }
        if (TypedNumber() is not int n)
        {
            NumberHint.Text = NumberBox.Text.Trim().Length == 0
                ? $"The next unused leaf of this book is No. {book.NextNumber:D6}."
                : "Type the number printed on the leaf (digits only).";
            return;
        }
        try
        {
            NumberHint.Text = _service.NumberProblem(book.BookId, n) is { } problem ? "⚠  " + problem : $"✓  No. {n:D6} is free in this book.";
        }
        catch (Exception ex) { NumberHint.Text = "⚠  " + ex.Message; }
    }

    private void Amount_Changed(object sender, TextChangedEventArgs e) => UpdateWords();

    private void UpdateWords()
    {
        if (WordsText == null) return;
        var text = AmountBox.Text.Trim();
        WordsText.Text = Money.TryParseCents(text, out var cents) ? AmountInWords.English(cents)
            : text.Length == 0 ? "Type the amount, for example 1,250.50" : "That is not a valid amount, for example 1,250.50";
    }

    private void NewPayee_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Permissions.PayeeEdit, this)) return;
        var before = _payees.Select(p => p.Id).ToHashSet();
        var win = new PayeeEditWindow(null, AppDb.Payees()) { Owner = this };
        if (win.ShowDialog() == true) LoadPayees(before);
    }

    // The payee chosen, or one with the name typed in full; a name not in the list can be added at once
    private Payee? ChosenPayee()
    {
        if (PayeeCombo.SelectedItem is Payee p) return p;
        var name = (PayeeCombo.Text ?? "").Trim();
        if (name.Length == 0) return null;
        var known = _payees.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (known != null) return known;

        if (!Perms.Can(Permissions.PayeeEdit)) return null;
        if (MessageBox.Show(this, $"\"{name}\" is not in your payees. Add this payee now?", "New payee",
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return null;
        var id = AppDb.Payees().Add(new Payee { Name = name });
        LoadPayees(null);
        var added = _payees.FirstOrDefault(x => x.Id == id);
        PayeeCombo.SelectedItem = added;
        return added;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (BookCombo.SelectedItem is not BookChoice book) { ShowError("Choose the cheque book the leaf came from."); return; }
        if (TypedNumber() is not int number) { ShowError("Type the cheque number printed on the leaf."); return; }
        if (!Money.TryParseCents(AmountBox.Text, out var cents)) { ShowError("Type the amount, for example 1,250.50."); return; }
        if (DatePick.SelectedDate is not DateTime date) { ShowError("Choose the date written on the cheque."); return; }
        if (_photo == null &&
            MessageBox.Show(this, "No photo is added. Save the cheque without its photo?", "No photo",
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        try
        {
            if (ChosenPayee() is not Payee payee) { ShowError("Choose the payee from the list, or click “+ New payee”."); return; }
            SavedChequeId = _service.RecordHandwritten(book.BookId, number, payee.Id, cents, date, InvoiceBox.Text, MemoBox.Text);
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); return; }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); return; }

        // The photo is kept with the cheque (the original if it is small enough, otherwise the smaller copy)
        if (_photo != null && _photoPath != null)
        {
            try
            {
                var original = new FileInfo(_photoPath);
                var keepOriginal = _turns == 0 && original.Length <= AttachmentRules.MaxBytes;
                var name = keepOriginal ? original.Name : Path.GetFileNameWithoutExtension(original.Name) + ".jpg";
                _service.AddAttachment(SavedChequeId.Value, name, keepOriginal ? File.ReadAllBytes(_photoPath) : _photo);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "The cheque was saved, but the photo could not be attached: " + ex.Message +
                                "\n\nAttach it from Cheques › More › Invoice and files.", "Cheque saved",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        DialogResult = true;
    }
}
