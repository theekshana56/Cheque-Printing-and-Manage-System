using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac.Views;

// A blank leaf from one of the books was given out and filled in by hand. The details are read from the photo the
// client sent (with AI, when the Admin turned it on) or typed, checked, and saved as an issued cheque with the photo.
// Built in code: a plain form.
public class HandwrittenChequeWindow : Window
{
    private const int ReadSide = 1568;           // pixels: enough to read, small enough to send quickly
    private static readonly FilePickerFileType PhotoType = new("Pictures (JPG, PNG)") { Patterns = new[] { "*.jpg", "*.jpeg", "*.png", "*.heic" } };

    private readonly ChequeService _service = Db.Cheques();
    private readonly Image _image = new() { Stretch = Stretch.Uniform, Margin = new Thickness(8) };
    private readonly TextBlock _noPhoto = new() { Text = "No photo yet", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _read = new() { Content = "Read details from photo", IsEnabled = false };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly ComboBox _book = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _number = new() { MaxLength = 9 };
    private readonly TextBlock _numberHint = new() { TextWrapping = TextWrapping.Wrap };
    private readonly AutoCompleteBox _payee = new() { FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 0, Watermark = "Type or choose the payee" };
    private readonly TextBox _amount = new() { Watermark = "e.g. 25,000.00" };
    private readonly TextBlock _words = new() { TextWrapping = TextWrapping.Wrap, FontStyle = FontStyle.Italic };
    private readonly CalendarDatePicker _date = new() { HorizontalAlignment = HorizontalAlignment.Stretch, SelectedDateFormat = CalendarDatePickerFormat.Long };
    private readonly TextBox _invoice = new() { MaxLength = 60 };
    private readonly TextBox _memo = new() { MaxLength = 300 };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#B42318"), IsVisible = false, Margin = new Thickness(0, 12, 0, 0) };

    private List<Payee> _payees = new();
    private List<BookChoice> _books = new();
    private string? _photoPath;
    private byte[]? _photo;                      // the photo made smaller, as PNG
    private bool _aiOn;

    public long? SavedChequeId { get; private set; }

    public HandwrittenChequeWindow()
    {
        Title = "Cheque written by hand";
        Width = 1040;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        foreach (var c in new Control[] { _status, _numberHint }) c.Classes.Add("hint");
        _read.Classes.Add("primary");
        _read.Click += Read_Click;
        _book.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<BookChoice>((b, _) => new TextBlock { Text = b?.AccountText });
        _book.SelectionChanged += (_, _) => CheckNumber();
        _number.TextChanged += (_, _) => CheckNumber();
        _amount.TextChanged += (_, _) => UpdateWords();
        _date.SelectedDate = DateTime.Today;

        // Left: the photo
        var title = new TextBlock { Text = "Cheque written by hand" };
        title.Classes.Add("title");
        var intro = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12),
            Text = "For a blank leaf from your cheque book that was filled in by hand. Add the photo the client sent, read its details or type them, check everything, and save. The cheque is recorded as issued, with the photo kept with it."
        };
        intro.Classes.Add("hint");
        var choose = new Button { Content = "Choose photo…" };
        choose.Classes.Add("secondary");
        choose.Click += ChoosePhoto_Click;
        var left = new StackPanel
        {
            Children =
            {
                title, intro,
                new Border { Background = Brush.Parse("#F2F4F7"), CornerRadius = new CornerRadius(8), Height = 320, Child = new Grid { Children = { _image, _noPhoto } } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0), Children = { choose, _read } },
                _status
            }
        };

        // Right: the details
        var newPayee = new Button { Content = "+ New payee", Padding = new Thickness(0) };
        newPayee.Classes.Add("link");
        newPayee.Click += NewPayee_Click;
        var payeeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        payeeRow.Children.Add(_payee);
        Grid.SetColumn(newPayee, 1);
        newPayee.Margin = new Thickness(8, 0, 0, 0);
        payeeRow.Children.Add(newPayee);
        var right = new StackPanel
        {
            Children =
            {
                Label("Bank account and cheque book"), _book,
                Label("Cheque number (printed on the leaf)"), _number, _numberHint,
                Label("Payee"), payeeRow,
                Label("Amount (LKR)"), _amount, _words,
                Label("Date on the cheque"), _date,
                Label("Invoice or bill number (optional)"), _invoice,
                Label("Memo (optional)"), _memo
            }
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,32,400") };
        grid.Children.Add(left);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        var cancel = new Button { Content = "Cancel" };
        cancel.Classes.Add("secondary");
        cancel.Click += (_, _) => Close();
        var save = new Button { Content = "Save cheque" };
        save.Classes.Add("primary");
        save.Click += Save_Click;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0), Children = { cancel, save } };

        Content = new StackPanel { Margin = new Thickness(28, 24), Children = { grid, _error, buttons } };

        LoadPayees(null);
        _books = _service.OpenBooks();
        _book.ItemsSource = _books;
        if (_books.Count > 0) _book.SelectedIndex = 0;
        else ShowError("There is no cheque book with unused numbers. Add the cheque book first (Bank accounts › Cheque books).");
        try { _aiOn = Db.PhotoReading().Load().On; } catch { _aiOn = false; }
        _status.Text = _aiOn ? "" : "Reading photos needs AI, which the Admin can turn on in Settings. Type the details from the photo.";
        UpdateWords();
    }

    private static TextBlock Label(string text)
    {
        var t = new TextBlock { Text = text };
        t.Classes.Add("label");
        return t;
    }

    private void ShowError(string message)
    {
        _error.Text = "⚠  " + message;
        _error.IsVisible = true;
    }

    private void LoadPayees(HashSet<long>? before)
    {
        _payees = Db.Payees().Search("", false).Where(p => p.IsActive).ToList();
        _payee.ItemsSource = _payees;
        _payee.ValueMemberBinding = new Avalonia.Data.Binding(nameof(Payee.Name));
        _payee.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Payee>((p, _) => new TextBlock { Text = p?.Name });
        if (before != null) _payee.SelectedItem = _payees.FirstOrDefault(p => !before.Contains(p.Id));
    }

    // ===== The photo =====

    private async void ChoosePhoto_Click(object? sender, RoutedEventArgs e)
    {
        var path = await Files.PickOpen(this, "Choose the photo of the cheque", PhotoType);
        if (path == null) return;
        _error.IsVisible = false;
        try
        {
            using var source = new Bitmap(path);
            var size = source.PixelSize;
            var longest = Math.Max(size.Width, size.Height);
            var s = longest > ReadSide ? (double)ReadSide / longest : 1.0;
            var target = new PixelSize(Math.Max(1, (int)(size.Width * s)), Math.Max(1, (int)(size.Height * s)));
            using var small = s < 1 ? source.CreateScaledBitmap(target, BitmapInterpolationMode.HighQuality) : null;
            using var stream = new MemoryStream();
            (small ?? source).Save(stream);
            _photo = stream.ToArray();
            _photoPath = path;
            _image.Source = new Bitmap(new MemoryStream(_photo));
            _noPhoto.IsVisible = false;
            _read.IsEnabled = _aiOn;
        }
        catch
        {
            _photo = null;
            _photoPath = null;
            ShowError("That file could not be opened as a picture. Use a JPG or PNG photo.");
        }
    }

    private async void Read_Click(object? sender, RoutedEventArgs e)
    {
        if (_photo == null) return;
        _read.IsEnabled = false;
        _status.Text = "Reading the photo…";
        try
        {
            var ai = Db.PhotoReading();
            var (key, model) = await Task.Run(() => (ai.ApiKey(), ai.Details().Model));
            if (key == null)
            {
                _status.Text = "Reading photos with AI is turned off. Type the details from the photo.";
                return;
            }
            var reading = await ChequePhotoAi.ReadAsync(key, _photo, "image/png", model);
            var found = Fill(reading);
            _status.Text = $"Read by {ChequePhotoAi.ProviderName(key)}. " + (found.Length == 0
                ? "Nothing could be read clearly: type the details from the photo."
                : $"Found {found}. Check every detail against the photo, and type what is missing.");
        }
        catch (Exception ex) { _status.Text = ex.Message + " Type the details from the photo."; }
        finally { _read.IsEnabled = _photo != null && _aiOn; }
    }

    private string Fill(ChequeReading r)
    {
        if (r.Number is int n)
        {
            _number.Text = n.ToString("D6");
            if (_book.SelectedItem is BookChoice chosen && _service.NumberProblem(chosen.BookId, n)?.Contains("not in this cheque book") == true)
            {
                var other = _books.FirstOrDefault(b => _service.NumberProblem(b.BookId, n)?.Contains("not in this cheque book") != true);
                if (other != null) _book.SelectedItem = other;
            }
        }
        if (r.AmountCents is long cents) _amount.Text = (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture);
        if (r.Date is DateTime d) _date.SelectedDate = d;
        if (r.Payee is { } name)
        {
            var match = _payees.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                     ?? _payees.FirstOrDefault(p => p.Name.Contains(name, StringComparison.OrdinalIgnoreCase)
                                                 || name.Contains(p.Name, StringComparison.OrdinalIgnoreCase));
            if (match != null) _payee.SelectedItem = match;
            else _payee.Text = name;
        }
        return r.FoundText;
    }

    // ===== The details =====

    private int? TypedNumber()
        => int.TryParse((_number.Text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    private void CheckNumber()
    {
        if (_book.SelectedItem is not BookChoice book) { _numberHint.Text = ""; return; }
        if (TypedNumber() is not int n)
        {
            _numberHint.Text = (_number.Text ?? "").Trim().Length == 0
                ? $"The next unused leaf of this book is No. {book.NextNumber:D6}."
                : "Type the number printed on the leaf (digits only).";
            return;
        }
        try { _numberHint.Text = _service.NumberProblem(book.BookId, n) is { } p ? "⚠  " + p : $"✓  No. {n:D6} is free in this book."; }
        catch (Exception ex) { _numberHint.Text = "⚠  " + ex.Message; }
    }

    private void UpdateWords()
    {
        var text = (_amount.Text ?? "").Trim();
        _words.Text = Money.TryParseCents(text, out var cents) ? AmountInWords.English(cents)
            : text.Length == 0 ? "Type the amount, for example 1,250.50" : "That is not a valid amount, for example 1,250.50";
    }

    private async void NewPayee_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Permissions.PayeeEdit, this)) return;
        var before = _payees.Select(p => p.Id).ToHashSet();
        var win = new PayeeEditWindow(null);
        await win.ShowDialog(this);
        if (win.Saved) LoadPayees(before);
    }

    private async Task<Payee?> ChosenPayee()
    {
        if (_payee.SelectedItem is Payee p) return p;
        var name = (_payee.Text ?? "").Trim();
        if (name.Length == 0) return null;
        var known = _payees.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (known != null) return known;
        if (!Perms.Can(Permissions.PayeeEdit)) return null;
        if (!await Dialogs.YesNo(this, $"\"{name}\" is not in your payees. Add this payee now?", "New payee")) return null;
        var id = Db.Payees().Add(new Payee { Name = name });
        LoadPayees(null);
        var added = _payees.FirstOrDefault(x => x.Id == id);
        _payee.SelectedItem = added;
        return added;
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        _error.IsVisible = false;
        if (_book.SelectedItem is not BookChoice book) { ShowError("Choose the cheque book the leaf came from."); return; }
        if (TypedNumber() is not int number) { ShowError("Type the cheque number printed on the leaf."); return; }
        if (!Money.TryParseCents(_amount.Text ?? "", out var cents)) { ShowError("Type the amount, for example 1,250.50."); return; }
        if (_date.SelectedDate is not DateTime date) { ShowError("Choose the date written on the cheque."); return; }
        if (_photo == null && !await Dialogs.YesNo(this, "No photo is added. Save the cheque without its photo?", "No photo")) return;

        try
        {
            if (await ChosenPayee() is not Payee payee) { ShowError("Choose the payee from the list, or click \"+ New payee\"."); return; }
            SavedChequeId = _service.RecordHandwritten(book.BookId, number, payee.Id, cents, date, _invoice.Text, _memo.Text);
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); return; }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); return; }

        if (_photo != null && _photoPath != null)
        {
            try
            {
                var original = new FileInfo(_photoPath);
                var keepOriginal = original.Length <= AttachmentRules.MaxBytes;
                var name = keepOriginal ? original.Name : Path.GetFileNameWithoutExtension(original.Name) + ".png";
                _service.AddAttachment(SavedChequeId.Value, name, keepOriginal ? await File.ReadAllBytesAsync(_photoPath) : _photo);
            }
            catch (Exception ex)
            {
                await Dialogs.Warn(this, "The cheque was saved, but the photo could not be attached: " + ex.Message +
                                         "\n\nAttach it from Cheques › More › Invoice and files.", "Cheque saved");
            }
        }
        Close();
    }
}
