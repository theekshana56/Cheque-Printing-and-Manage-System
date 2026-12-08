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

    // The first line of the payee list, as in QuickBooks: choosing it adds a payee (with the name typed so far)
    private static readonly Payee AddNewPayee = new() { Id = -1, Name = "+ Add new payee…" };
    private string _typedPayee = "";
    private ChequeRow? _existing;                 // editing a draft: its book is fixed
    private bool _canChangeNumber;
    private bool _numberTyped;                    // the Admin typed another number than the usual one
    private string? _crossing;                    // chosen here; null = the layout's usual crossing
    private string _usualCrossing = CrossingStyles.AcPayee;
    private bool _filling;                        // the boxes are being filled from code: no "changed" events
    private bool _matchRealChequeAspect;
    private static readonly Dictionary<long, string> UsualCrossings = new();

    // Something on the leaf was changed (the page hides its messages)
    public event Action? Changed;
    public event Action? MemoChanged;
    // Enter in the amount box
    public event Action? EnterPressed;

    public ChequeLeaf()
    {
        InitializeComponent();
        MemoBox.TextChanged += (_, _) => MemoChanged?.Invoke();
        ShowCrossing();
        ShowWords();
        PreviewKeyDown += Browse_KeyDown;
    }

    public double HeightOutsideLeaf => Math.Max(0, ActualHeight - Leaf.ActualHeight);

    // ===== Back and forward through the cheques of the account (like QuickBooks' Previous and Next) =====

    private IReadOnlyList<BookChoice> _books = Array.Empty<BookChoice>();
    private bool _canChangeNew;                    // may the Admin type another number on a new cheque
    private List<ChequeRow> _history = new();
    private int _position = -1;                    // -1: a new cheque

    // The cheque being looked at with the arrows, or null for a new cheque
    public ChequeRow? Viewing => _position >= 0 && _position < _history.Count ? _history[_position] : null;

    // Looked at with the arrows but printed, void or already sent to the printer: it cannot be changed here
    public bool IsLocked => Viewing is { } c && (c.Status != "DRAFT" || c.PrintSentAt != null);

    // The arrows are shown (Home page)
    public bool AllowBrowse
    {
        get => BrowsePanel.Visibility == Visibility.Visible;
        set => BrowsePanel.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    public bool ShowMemo
    {
        set => MemoRow.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    // Extra height the host can give the leaf (Home fills its card with it): spread evenly over the
    // gaps between the rows, so the cheque grows taller like a real leaf instead of leaving a blank band.
    private double _extraSpace;
    public double ExtraSpace => _extraSpace;

    public const double MaxExtraSpace = 260;

    public void SetExtraSpace(double extra)
    {
        extra = Math.Floor(Math.Clamp(extra, 0, MaxExtraSpace));
        if (Math.Abs(extra - _extraSpace) < 2) return;     // tiny changes are ignored, so it cannot flicker
        _extraSpace = extra;
        var gap = extra / 5;
        Leaf.Padding = new Thickness(18, 10 + gap / 2, 18, 8 + gap / 2);
        PayRow.Margin = new Thickness(0, 10 + gap, 0, 0);
        WordsRow.Margin = new Thickness(0, 10 + gap, 0, 0);
        MemoRow.Margin = new Thickness(0, 10 + gap, 0, 0);
        MicrRow.Margin = new Thickness(-4, 6 + gap, 0, 0);
    }

    public bool MatchRealChequeAspect
    {
        get => _matchRealChequeAspect;
        set
        {
            _matchRealChequeAspect = value;
            if (value && Leaf.ActualWidth > 0) FitRealChequeHeight(Leaf.ActualWidth);
        }
    }

    private void Leaf_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!MatchRealChequeAspect || e.NewSize.Width <= 0) return;
        FitRealChequeHeight(e.NewSize.Width);
    }

    private void FitRealChequeHeight(double width)
    {
        // Let the leaf take the natural height of its content, so there is no empty band below the
        // cheque. Keeping the full width (set by the host) still gives the cheque a true, wide shape.
        if (!double.IsNaN(Leaf.Height)) Leaf.Height = double.NaN;
    }

    // Another cheque (or a new one) is on the leaf now: the page changes its buttons
    public event Action? ViewChanged;

    private void Prev_Click(object sender, RoutedEventArgs e) => Step(-1);

    // Looking back at an old cheque: the position button goes straight back to a new one.
    // On the new cheque it does nothing, so nothing typed is lost.
    private void Position_Click(object sender, RoutedEventArgs e)
    {
        if (_position >= 0) BackToNew();
    }
    private void Next_Click(object sender, RoutedEventArgs e) => Step(+1);

    // Alt+Left and Alt+Right, like back and forward in a web browser
    private void Browse_KeyDown(object sender, KeyEventArgs e)
    {
        if (!AllowBrowse || Keyboard.Modifiers != ModifierKeys.Alt) return;
        if (e.SystemKey == Key.Left) { Step(-1); e.Handled = true; }
        else if (e.SystemKey == Key.Right) { Step(+1); e.Handled = true; }
    }

    private void Step(int by)
    {
        if (_position < 0)
        {
            if (by > 0) return;                                  // already at the new cheque
            if (BankAccountId is not long account) return;
            try { _history = AppDb.Cheques().ForAccount(account); }
            catch { return; }
            if (_history.Count == 0) { PositionText.Text = "No cheques yet"; return; }
            _position = _history.Count - 1;
        }
        else
        {
            var next = _position + by;
            if (next < 0) return;                                // the first cheque of the account
            if (next >= _history.Count) { BackToNew(); return; } // after the last one: a new cheque
            _position = next;
        }
        ShowViewing();
    }

    private void ShowViewing()
    {
        // Read again, so it is shown as it is now
        var c = AppDb.Cheques().Get(_history[_position].Id) ?? _history[_position];
        _history[_position] = c;
        var locked = IsLocked;
        LoadExisting(c, _canChangeNew && !locked);
        LeafContent.IsEnabled = !locked;
        StampText.Text = c.Status == "VOID" ? "VOID" : c.Status == "PRINTED" ? (c.ByHand ? "WRITTEN BY HAND" : "PRINTED") : locked ? "SENT TO PRINTER" : "";
        StampText.Foreground = new SolidColorBrush(c.Status == "VOID" ? Color.FromRgb(0xB4, 0x23, 0x18) : Color.FromRgb(0x10, 0x18, 0x28));
        StampText.Visibility = StampText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PositionText.Text = $"{_position + 1} of {_history.Count}" + (c.Status == "DRAFT" && !locked ? " · draft" : "");
        PositionGlyph.Visibility = Visibility.Collapsed;
        PositionButton.Cursor = Cursors.Hand;
        PositionButton.ToolTip = "Back to a new cheque";
        NextButton.IsEnabled = true;
        PrevButton.IsEnabled = _position > 0;
        ViewChanged?.Invoke();
    }

    // Back to a new, empty cheque
    public void BackToNew()
    {
        _position = -1;
        _history.Clear();
        LoadNew(_books, (BookCombo.SelectedItem as BookChoice)?.BookId ?? _books.FirstOrDefault()?.BookId, _canChangeNew);
        Clear();
        Date = DateTime.Today;
        ViewChanged?.Invoke();
    }

    // ===== Filling the leaf =====

    // A new cheque: the books to choose from. preferBookId: the book to start with, if it is in the list.
    public void LoadNew(IReadOnlyList<BookChoice> books, long? preferBookId, bool canChangeNumber)
    {
        _existing = null;
        _canChangeNumber = canChangeNumber;
        _canChangeNew = canChangeNumber;
        _books = books;
        _position = -1;
        _history.Clear();
        LeafContent.IsEnabled = true;
        StampText.Visibility = Visibility.Collapsed;
        PositionText.Text = "New cheque";
        PositionGlyph.Visibility = Visibility.Visible;
        PositionButton.Cursor = Cursors.Arrow;
        PositionButton.ToolTip = "A new cheque: fill it in below";
        PrevButton.IsEnabled = true;
        NextButton.IsEnabled = false;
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
            PayeeCombo.ItemsSource = new[] { AddNewPayee }.Concat(_payees).ToList();
            if (before != null) PayeeCombo.SelectedItem = _payees.FirstOrDefault(p => !before.Contains(p.Id));
        }
        catch { /* the page shows the problem when saving */ }
    }

    // Starts the cheque with these details (a planned payment from the calendar)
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
        LoadNew(books, keep, _canChangeNew);
    }

    // ===== What was typed =====

    public BookChoice? Book => BookCombo.SelectedItem as BookChoice;
    public long? BankAccountId => _existing?.BankAccountId ?? Book?.BankAccountId;
    public string? Memo
    {
        get => MemoBox.Text;
        set
        {
            var text = value ?? "";
            if (MemoBox.Text != text) MemoBox.Text = text;
        }
    }
    public string? Crossing => _crossing;
    public bool HasBooks => _existing != null || BookCombo.Items.Count > 0;

    // The payee chosen, or typed exactly as saved
    public Payee? ChosenPayee()
    {
        if (PayeeCombo.SelectedItem is Payee { Id: > 0 } p) return p;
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
        // A dashed box and a pencil show that it can be changed
        NumberFrame.Visibility = _canChangeNumber ? Visibility.Visible : Visibility.Collapsed;
        NumberPencil.Visibility = _canChangeNumber ? Visibility.Visible : Visibility.Collapsed;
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

    private void Payee_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (PayeeCombo.Text != AddNewPayee.Name) _typedPayee = PayeeCombo.Text ?? "";
        if (!_filling) Changed?.Invoke();
    }

    private void Payee_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PayeeCombo.SelectedItem == AddNewPayee)
        {
            if (_filling) return;
            if (!PayeeCombo.IsDropDownOpen)
            {
                // Moving with the arrow keys with the list closed: step over it to the first payee
                PayeeCombo.SelectedIndex = PayeeCombo.Items.Count > 1 ? 1 : -1;
                return;
            }
            var typed = _typedPayee.Trim();
            Dispatcher.BeginInvoke(new Action(() => AddPayee(typed)));
            return;
        }
        if (!_filling) Changed?.Invoke();
    }

    // "+ Add new payee…": the payee window with the name typed so far; the new payee is then chosen
    private void AddPayee(string typed)
    {
        _filling = true;
        PayeeCombo.SelectedItem = null;
        PayeeCombo.Text = typed;
        _filling = false;

        var before = _payees.Select(p => p.Id).ToHashSet();
        var win = new PayeeEditWindow(null, AppDb.Payees()) { Owner = Window.GetWindow(this) };
        if (typed.Length > 0) win.NameBox.Text = typed;
        if (win.ShowDialog() == true) LoadPayees(before);
        Changed?.Invoke();
        PayeeCombo.Focus();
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
