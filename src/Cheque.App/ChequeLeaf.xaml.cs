using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

// The cheque leaf on screen, used by the Home page and by the "Write cheque" window. It only collects what is
// typed; the page or window that holds it saves the cheque (the same ChequeService calls as before).
public partial class ChequeLeaf : UserControl
{
    private List<Payee> _payees = new();
    private ChequeRow? _existing;                 // editing a draft: its book is fixed
    private bool _canChangeNumber;
    private bool _numberTyped;                    // the Admin typed another number than the usual one
    private string? _crossing;                    // chosen here; null = the layout's usual crossing
    private string _usualCrossing = CrossingStyles.AcPayee;
    private bool _filling;                        // the boxes are being filled from code: no "changed" events
    private static readonly Dictionary<long, string> UsualCrossings = new();

    // Something on the leaf was changed (the page hides its messages)
    public event Action? Changed;
    // Enter in the amount box
    public event Action? EnterPressed;

    public ChequeLeaf()
    {
        InitializeComponent();
        ShowCrossing();
        ShowWords();
    }

    // ===== Filling the leaf =====

    // A new cheque: the books to choose from. preferBookId: the book to start with, if it is in the list.
    public void LoadNew(IReadOnlyList<BookChoice> books, long? preferBookId, bool canChangeNumber)
    {
        _existing = null;
        _canChangeNumber = canChangeNumber;
        UsualCrossings.Clear();                   // the layouts may have changed since
        BookCombo.Visibility = Visibility.Visible;
        AccountText.Visibility = Visibility.Collapsed;
        LeftChip.Visibility = Visibility.Visible;
        BookCombo.ItemsSource = books;
        NoBooksNote.Visibility = books.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BookCombo.SelectedItem = books.FirstOrDefault(b => b.BookId == preferBookId) ?? books.FirstOrDefault();
        if (books.Count == 0) ShowBook(null);
        if (Date == null) Date = DateTime.Today;
        LoadPayees(null);
        SetNumberRules();
    }

    // A draft being edited: its book and bank are fixed
    public void LoadExisting(ChequeRow cheque, bool canChangeNumber)
    {
        _existing = cheque;
        _canChangeNumber = canChangeNumber;
        BookCombo.Visibility = Visibility.Collapsed;
        LeftChip.Visibility = Visibility.Collapsed;
        AccountText.Text = cheque.BankText;
        AccountText.Visibility = Visibility.Visible;
        NoBooksNote.Visibility = Visibility.Collapsed;
        LoadPayees(null);

        _filling = true;
        PayeeCombo.SelectedItem = _payees.FirstOrDefault(p => p.Id == cheque.PayeeId);
        AmountBox.Text = cheque.AmountCents is long c ? Money.Format(c) : "";
        if (DateTime.TryParse(cheque.ChequeDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) Date = d;
        MemoBox.Text = cheque.Memo ?? "";
        _filling = false;

        ShowBank(cheque.BankName, null, cheque.Last4, cheque.BankAccountId);
        _crossing = cheque.Crossing;
        ShowCrossing();
        ShowNumber(cheque.Number);
        SetNumberRules();
        ShowWords();
    }

    // Active payees (and the draft's own payee even if deactivated since); after "+ New" the new one is chosen
    public void LoadPayees(HashSet<long>? before)
    {
        try
        {
            _payees = AppDb.Payees().Search("", true).Where(p => p.IsActive || p.Id == _existing?.PayeeId).ToList();
            PayeeCombo.ItemsSource = _payees;
            if (before != null) PayeeCombo.SelectedItem = _payees.FirstOrDefault(p => !before.Contains(p.Id));
        }
        catch { /* the page shows the problem when saving */ }
    }

    // Starts the cheque with these details (a planned payment from the calendar, or "More options")
    public void Prefill(long? bankAccountId, long? payeeId, string? payeeName, long amountCents, DateTime date, string? memo)
    {
        _filling = true;
        if (_existing == null && bankAccountId is long account &&
            BookCombo.Items.OfType<BookChoice>().FirstOrDefault(b => b.BankAccountId == account) is BookChoice book)
            BookCombo.SelectedItem = book;
        var payee = _payees.FirstOrDefault(p => p.Id == payeeId);
        PayeeCombo.SelectedItem = payee;
        if (payee == null) PayeeCombo.Text = payeeName ?? "";
        AmountBox.Text = amountCents > 0 ? Money.Format(amountCents) : "";
        Date = date;
        MemoBox.Text = memo ?? "";
        _filling = false;
        ShowWords();
    }

    // Empty for the next cheque (the book and the date stay)
    public void Clear()
    {
        _filling = true;
        PayeeCombo.SelectedItem = null;
        PayeeCombo.Text = "";
        AmountBox.Text = "";
        MemoBox.Text = "";
        _filling = false;
        _crossing = null;
        ShowCrossing();
        ShowWords();
    }

    // The books again (after a cheque was saved the next number moved on)
    public void RefreshBooks(IReadOnlyList<BookChoice> books)
    {
        var keep = (BookCombo.SelectedItem as BookChoice)?.BookId;
        LoadNew(books, keep, _canChangeNumber);
    }

    // ===== What was typed =====

    public BookChoice? Book => BookCombo.SelectedItem as BookChoice;
    public long? BankAccountId => _existing?.BankAccountId ?? Book?.BankAccountId;
    public string? Memo => string.IsNullOrWhiteSpace(MemoBox.Text) ? null : MemoBox.Text.Trim();
    public string? Crossing => _crossing;
    public bool HasBooks => _existing != null || BookCombo.Items.Count > 0;

    // The payee chosen, or typed exactly as saved
    public Payee? ChosenPayee()
    {
        if (PayeeCombo.SelectedItem is Payee p) return p;
        var typed = PayeeCombo.Text?.Trim() ?? "";
        return typed.Length == 0 ? null
            : _payees.FirstOrDefault(x => string.Equals(x.Name.Trim(), typed, StringComparison.OrdinalIgnoreCase));
    }

    public bool TryAmount(out long cents) => Money.TryParseCents(AmountBox.Text, out cents) && cents > 0;

    // The date from the three boxes, or null when it is not a real date
    public DateTime? Date
    {
        get
        {
            if (int.TryParse(DayBox.Text, out var d) && int.TryParse(MonthBox.Text, out var m) &&
                int.TryParse(YearBox.Text, out var y) && YearBox.Text.Length == 4 &&
                m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m))
                return new DateTime(y, m, d);
            return null;
        }
        set
        {
            var was = _filling;
            _filling = true;
            DayBox.Text = value?.ToString("dd", CultureInfo.InvariantCulture) ?? "";
            MonthBox.Text = value?.ToString("MM", CultureInfo.InvariantCulture) ?? "";
            YearBox.Text = value?.ToString("yyyy", CultureInfo.InvariantCulture) ?? "";
            _filling = was;
        }
    }

    // The number the Admin typed instead of the usual one (null: the usual one), or a problem with it
    public int? ChosenNumber => _numberTyped && TypedNumber() is int n && n != UsualNumber ? n : null;

    public string? NumberProblem()
    {
        if (!_numberTyped) return null;
        if (TypedNumber() is not int n) return "Type the cheque number (digits only), or clear the box to use the next number.";
        if (n == UsualNumber || BookId is not long bookId) return null;
        try { return AppDb.Cheques().NumberProblem(bookId, n, _existing?.Id); }
        catch (Exception ex) { return ex.Message; }
    }

    public void FocusPayee() => PayeeCombo.Focus();
    public void FocusAmount()
    {
        AmountBox.Focus();
        AmountBox.CaretIndex = AmountBox.Text.Length;
    }

    // ===== The bank, the book and the number =====

    private long? BookId => _existing?.BookId ?? Book?.BookId;
    private int? UsualNumber => _existing?.Number ?? Book?.NextNumber;

    private void Book_Changed(object sender, SelectionChangedEventArgs e)
    {
        ShowBook(Book);
        Changed?.Invoke();
    }

    private void ShowBook(BookChoice? book)
    {
        LeftText.Text = book == null ? "" : $"{book.Left} leaves left";
        LeftChip.Visibility = book == null ? Visibility.Collapsed : Visibility.Visible;
        _numberTyped = false;
        ShowInBookList(null);
        ShowNumber(book?.NextNumber);
        if (book != null) ShowBank(book.BankName, book.Branch, book.Last4, book.BankAccountId);
        else ShowBank("", null, null, null);
    }

    // The bank's name and colour on the leaf, and its usual crossing
    private void ShowBank(string bankName, string? branch, string? last4, long? accountId)
    {
        BankNameText.Text = bankName;
        BranchText.Text = string.IsNullOrWhiteSpace(branch) ? "" : branch.Trim() + " branch";
        BranchText.Visibility = BranchText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        var colours = BankColours.For(bankName);
        var tint = (Color)ColorConverter.ConvertFromString(colours.Tint);
        var line = (Color)ColorConverter.ConvertFromString(colours.Line);
        BankNameText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colours.Ink));
        Leaf.BorderBrush = new SolidColorBrush(line);
        Leaf.Background = Pattern(tint, line);
        _last4 = last4;
        ShowMicr();

        _usualCrossing = CrossingStyles.AcPayee;
        if (accountId is long id)
        {
            if (!UsualCrossings.TryGetValue(id, out var usual))
            {
                try { usual = AppDb.Templates().Get(id).Layout.DefaultCrossing; }
                catch { usual = CrossingStyles.AcPayee; }
                UsualCrossings[id] = usual;
            }
            _usualCrossing = usual;
        }
        ShowCrossing();
    }

    // The fine diagonal lines of a cheque leaf, drawn once as a small tile (light on the computer)
    private static Brush Pattern(Color tint, Color line)
    {
        var lines = new GeometryDrawing(null, new Pen(new SolidColorBrush(Color.FromArgb(70, line.R, line.G, line.B)), 1),
                                        new LineGeometry(new Point(0, 14), new Point(14, 0)));
        var back = new GeometryDrawing(new SolidColorBrush(tint), null, new RectangleGeometry(new Rect(0, 0, 14, 14)));
        var group = new DrawingGroup();
        group.Children.Add(back);
        group.Children.Add(lines);
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 14, 14), ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 14, 14), ViewboxUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    private string? _last4;

    // The rest of the strip after the cheque number (the number itself is in its own box)
    private void ShowMicr()
    {
        if (MicrText == null) return;
        MicrText.Text = $"\u2448   \u2446\u2022\u2022\u2022\u2022\u2446   {(_last4 ?? "").PadLeft(4, '\u2022')}\u2448";
    }

    private void SetNumberRules()
    {
        NumberBox.IsReadOnly = !_canChangeNumber;
        NumberBox.IsTabStop = _canChangeNumber;
        NumberBox.Cursor = _canChangeNumber ? Cursors.IBeam : Cursors.Arrow;
        NumberBox.ToolTip = _canChangeNumber
            ? "Click and type another free number from this book (like an invoice number in QuickBooks)"
            : "The next leaf of the book. Only the Admin can change it.";
    }

    private void ShowNumber(int? number)
    {
        var was = _filling;
        _filling = true;
        NumberBox.Text = number?.ToString("D6", CultureInfo.InvariantCulture) ?? "";
        _filling = was;
        _numberTyped = false;
        NumberHint.Visibility = Visibility.Collapsed;
        ShowMicr();
    }

    private int? TypedNumber()
        => int.TryParse(NumberBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    // Says straight away whether the typed number's leaf is free; the book list follows it
    private void Number_Changed(object sender, TextChangedEventArgs e)
    {
        if (_filling || NumberBox == null) return;
        _numberTyped = true;
        ShowMicr();
        Changed?.Invoke();
        var n = TypedNumber();
        if (n == null || n == UsualNumber)
        {
            ShowInBookList(null);
            NumberHint.Visibility = n == null ? Visibility.Visible : Visibility.Collapsed;
            NumberHint.Text = "Type the number printed on the cheque leaf (digits only).";
            return;
        }
        ShowInBookList(n);
        var problem = NumberProblem();
        NumberHint.Text = problem != null
            ? "⚠  " + problem
            : $"✓  No. {n:D6} is free. Any numbers skipped before it stay free and are used for the next cheques.";
        NumberHint.Visibility = Visibility.Visible;
        if (problem != null) ShowInBookList(n, usable: false);
    }

    // Leaving the box empty: back to the usual number
    private void Number_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (TypedNumber() == null) ShowNumber(UsualNumber);
        else NumberBox.Text = TypedNumber()!.Value.ToString("D6", CultureInfo.InvariantCulture);
    }

    private void ShowInBookList(int? number, bool usable = true)
    {
        foreach (var b in BookCombo.Items.OfType<BookChoice>())
        {
            var mine = ReferenceEquals(b, BookCombo.SelectedItem);
            b.ChosenNumber = mine ? number : null;
            b.ChosenUsable = !mine || usable;
        }
    }

    // ===== The crossing: click it on the leaf to choose =====

    private void Crossing_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = CrossingButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var shown = _crossing ?? _usualCrossing;
        foreach (var style in CrossingStyles.All)
        {
            var item = new MenuItem
            {
                Header = CrossingStyles.Label(style) + (style == _usualCrossing ? "  (usual)" : ""),
                IsCheckable = true,
                IsChecked = style == shown
            };
            var chosen = style;
            item.Click += (_, _) =>
            {
                _crossing = chosen == _usualCrossing ? null : chosen;
                ShowCrossing();
                Changed?.Invoke();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void ShowCrossing()
    {
        if (CrossingMark == null) return;
        var style = _crossing ?? _usualCrossing;
        var none = style == CrossingStyles.None;
        CrossingMark.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        NoCrossingText.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        CrossingText.Text = style switch
        {
            CrossingStyles.AcPayee => "A/C PAYEE ONLY",
            CrossingStyles.AcPayeeNotNegotiable => "A/C PAYEE ONLY · NOT NEG.",
            _ => ""
        };
        CrossingText.FontSize = style == CrossingStyles.AcPayeeNotNegotiable ? 7 : 8.5;
        CrossingButton.ToolTip = $"Crossing: {CrossingStyles.Label(style)}. Click to change it for this cheque.";
    }

    // ===== Date boxes: typing moves on to the next box =====

    private void Digits_Only(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsDigit);

    private void DatePart_Changed(object sender, TextChangedEventArgs e)
    {
        if (_filling) return;
        var box = (TextBox)sender;
        if (box.Text.Length == box.MaxLength && box.IsKeyboardFocused)
        {
            if (box == DayBox) { MonthBox.Focus(); MonthBox.SelectAll(); }
            else if (box == MonthBox) { YearBox.Focus(); YearBox.SelectAll(); }
        }
        Changed?.Invoke();
    }

    private void Calendar_Click(object sender, RoutedEventArgs e)
    {
        var d = Date ?? DateTime.Today;
        DateCalendar.SelectedDate = d;
        DateCalendar.DisplayDate = d;
        CalendarPopup.IsOpen = true;
    }

    private void Calendar_Picked(object? sender, SelectionChangedEventArgs e)
    {
        if (DateCalendar.SelectedDate is not DateTime d) return;
        Date = d;
        CalendarPopup.IsOpen = false;
        Mouse.Capture(null);              // the calendar keeps the mouse after a click
        Changed?.Invoke();
    }

    // ===== Payee and amount =====

    private void Payee_TextChanged(object sender, TextChangedEventArgs e) { if (!_filling) Changed?.Invoke(); }
    private void Payee_Changed(object sender, SelectionChangedEventArgs e) { if (!_filling) Changed?.Invoke(); }

    private void NewPayee_Click(object sender, RoutedEventArgs e)
    {
        var before = _payees.Select(p => p.Id).ToHashSet();
        var win = new PayeeEditWindow(null, AppDb.Payees()) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true) LoadPayees(before);
    }

    private void Amount_Changed(object sender, TextChangedEventArgs e)
    {
        ShowWords();
        if (!_filling) Changed?.Invoke();
    }

    // The amount is shown with its commas once the box is left (1250.5 becomes 1,250.50)
    private void Amount_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (TryAmount(out var cents)) AmountBox.Text = Money.Format(cents);
    }

    private void Amount_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        EnterPressed?.Invoke();
    }

    private void ShowWords()
    {
        if (WordsText == null) return;
        var text = AmountBox.Text.Trim();
        if (Money.TryParseCents(text, out var cents) && cents > 0)
        {
            WordsText.Text = AmountInWords.English(cents);
            WordsText.Foreground = (Brush)FindResource("TextBrush");
        }
        else
        {
            WordsText.Text = text.Length == 0 ? "The amount in words appears here" : "That is not a valid amount, for example 1,250.50";
            WordsText.Foreground = (Brush)FindResource(text.Length == 0 ? "TextMutedBrush" : "DangerBrush");
        }
    }
}
