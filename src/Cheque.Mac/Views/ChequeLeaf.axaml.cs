using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac.Views;

// The cheque leaf on screen (the same as Windows), used by the Home page and by the "Write cheque" window. It only
// collects what is typed; the page or window that holds it saves the cheque.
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
    private bool _filling;
    private string? _last4;
    private static readonly Dictionary<long, string> UsualCrossings = new();

    public event Action? Changed;
    public event Action? EnterPressed;

    public ChequeLeaf()
    {
        InitializeComponent();
        foreach (var box in new[] { DayBox, MonthBox, YearBox })
            box.AddHandler(TextInputEvent, (_, e) => { if (e.Text != null && !e.Text.All(char.IsDigit)) e.Handled = true; },
                           RoutingStrategies.Tunnel);
        ShowCrossing();
        ShowWords();
        AddHandler(KeyDownEvent, Browse_KeyDown, RoutingStrategies.Tunnel);
    }

    // ===== Back and forward through the cheques of the account (like QuickBooks' Previous and Next) =====

    private IReadOnlyList<BookChoice> _books = Array.Empty<BookChoice>();
    private bool _canChangeNew;
    private List<ChequeRow> _history = new();
    private int _position = -1;                    // -1: a new cheque

    public ChequeRow? Viewing => _position >= 0 && _position < _history.Count ? _history[_position] : null;
    public bool IsLocked => Viewing is { } c && (c.Status != "DRAFT" || c.PrintSentAt != null);

    public bool AllowBrowse
    {
        get => BrowsePanel.IsVisible;
        set => BrowsePanel.IsVisible = value;
    }

    public event Action? ViewChanged;

    private void Prev_Click(object? sender, RoutedEventArgs e) => Step(-1);
    private void Next_Click(object? sender, RoutedEventArgs e) => Step(+1);

    // Option+Left and Option+Right (Alt on Windows keyboards)
    private void Browse_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!AllowBrowse || e.KeyModifiers != KeyModifiers.Alt) return;
        if (e.Key == Key.Left) { Step(-1); e.Handled = true; }
        else if (e.Key == Key.Right) { Step(+1); e.Handled = true; }
    }

    private void Step(int by)
    {
        if (_position < 0)
        {
            if (by > 0) return;
            if (BankAccountId is not long account) return;
            try { _history = Db.Cheques().ForAccount(account); }
            catch { return; }
            if (_history.Count == 0) { PositionText.Text = "No cheques yet"; return; }
            _position = _history.Count - 1;
        }
        else
        {
            var next = _position + by;
            if (next < 0) return;
            if (next >= _history.Count) { BackToNew(); return; }
            _position = next;
        }
        ShowViewing();
    }

    private void ShowViewing()
    {
        var c = Db.Cheques().Get(_history[_position].Id) ?? _history[_position];
        _history[_position] = c;
        var locked = IsLocked;
        LoadExisting(c, _canChangeNew && !locked);
        LeafContent.IsEnabled = !locked;
        StampText.Text = c.Status == "VOID" ? "VOID" : c.Status == "PRINTED" ? (c.ByHand ? "WRITTEN BY HAND" : "PRINTED") : locked ? "SENT TO PRINTER" : "";
        StampText.Foreground = Brush.Parse(c.Status == "VOID" ? "#B42318" : "#101828");
        StampText.IsVisible = (StampText.Text ?? "").Length > 0;
        PositionText.Text = $"{_position + 1} of {_history.Count}" + (c.Status == "DRAFT" && !locked ? " · draft" : "");
        NextButton.IsEnabled = true;
        PrevButton.IsEnabled = _position > 0;
        ViewChanged?.Invoke();
    }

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

    public void LoadNew(IReadOnlyList<BookChoice> books, long? preferBookId, bool canChangeNumber)
    {
        _existing = null;
        _canChangeNumber = canChangeNumber;
        _canChangeNew = canChangeNumber;
        _books = books;
        _position = -1;
        _history.Clear();
        LeafContent.IsEnabled = true;
        StampText.IsVisible = false;
        PositionText.Text = "New cheque";
        PrevButton.IsEnabled = true;
        NextButton.IsEnabled = false;
        UsualCrossings.Clear();
        BookCombo.IsVisible = true;
        AccountText.IsVisible = false;
        BookCombo.ItemsSource = books;
        NoBooksNote.IsVisible = books.Count == 0;
        BookCombo.SelectedItem = books.FirstOrDefault(b => b.BookId == preferBookId) ?? books.FirstOrDefault();
        if (books.Count == 0) ShowBook(null);
        if (Date == null) Date = DateTime.Today;
        LoadPayees(null);
        SetNumberRules();
    }

    public void LoadExisting(ChequeRow cheque, bool canChangeNumber)
    {
        _existing = cheque;
        _canChangeNumber = canChangeNumber;
        BookCombo.IsVisible = false;
        LeftChip.IsVisible = false;
        AccountText.Text = cheque.BankText;
        AccountText.IsVisible = true;
        NoBooksNote.IsVisible = false;
        LoadPayees(null);

        _filling = true;
        PayeeBox.SelectedItem = _payees.FirstOrDefault(p => p.Id == cheque.PayeeId);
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

    public void LoadPayees(HashSet<long>? before)
    {
        try
        {
            _payees = Db.Payees().Search("", true).Where(p => p.IsActive || p.Id == _existing?.PayeeId).ToList();
            PayeeBox.ItemsSource = new[] { AddNewPayee }.Concat(_payees).ToList();
            PayeeBox.ValueMemberBinding = new Avalonia.Data.Binding(nameof(Payee.Name));
            // "+ Add new payee…" stays at the top whatever is typed
            PayeeBox.ItemFilter = (search, item) => item is Payee p &&
                (p.Id < 0 || string.IsNullOrEmpty(search) || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase));
            PayeeBox.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Payee>((p, _) => p is { Id: < 0 }
                ? new TextBlock { Text = p.Name, FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = Avalonia.Media.Brush.Parse("#0F4C81") }
                : new TextBlock { Text = p?.Name });
            if (before != null) PayeeBox.SelectedItem = _payees.FirstOrDefault(p => !before.Contains(p.Id));
        }
        catch { /* the page shows the problem when saving */ }
    }

    public void Prefill(long? bankAccountId, long? payeeId, string? payeeName, long amountCents, DateTime date, string? memo)
    {
        _filling = true;
        if (_existing == null && bankAccountId is long account &&
            (BookCombo.ItemsSource as IEnumerable<BookChoice>)?.FirstOrDefault(b => b.BankAccountId == account) is BookChoice book)
            BookCombo.SelectedItem = book;
        var payee = _payees.FirstOrDefault(p => p.Id == payeeId);
        PayeeBox.SelectedItem = payee;
        if (payee == null) PayeeBox.Text = payeeName ?? "";
        AmountBox.Text = amountCents > 0 ? Money.Format(amountCents) : "";
        Date = date;
        MemoBox.Text = memo ?? "";
        _filling = false;
        ShowWords();
    }

    public void Clear()
    {
        _filling = true;
        PayeeBox.SelectedItem = null;
        PayeeBox.Text = "";
        AmountBox.Text = "";
        MemoBox.Text = "";
        _filling = false;
        _crossing = null;
        ShowCrossing();
        ShowWords();
    }

    public void RefreshBooks(IReadOnlyList<BookChoice> books)
        => LoadNew(books, (BookCombo.SelectedItem as BookChoice)?.BookId, _canChangeNew);

    // ===== What was typed =====

    public BookChoice? Book => BookCombo.SelectedItem as BookChoice;
    public long? BankAccountId => _existing?.BankAccountId ?? Book?.BankAccountId;
    public string? Memo => string.IsNullOrWhiteSpace(MemoBox.Text) ? null : MemoBox.Text.Trim();
    public string? Crossing => _crossing;

    public Payee? ChosenPayee()
        => (PayeeBox.SelectedItem is Payee { Id: > 0 } chosen ? chosen : null)
           ?? _payees.FirstOrDefault(p => string.Equals(p.Name.Trim(), (PayeeBox.Text ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    public bool TryAmount(out long cents) => Money.TryParseCents(AmountBox.Text ?? "", out cents) && cents > 0;

    public DateTime? Date
    {
        get
        {
            if (int.TryParse(DayBox.Text, out var d) && int.TryParse(MonthBox.Text, out var m) &&
                int.TryParse(YearBox.Text, out var y) && (YearBox.Text ?? "").Length == 4 &&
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

    public int? ChosenNumber => _numberTyped && TypedNumber() is int n && n != UsualNumber ? n : null;

    public string? NumberProblem()
    {
        if (!_numberTyped) return null;
        if (TypedNumber() is not int n) return "Type the cheque number (digits only), or clear the box to use the next number.";
        if (n == UsualNumber || BookId is not long bookId) return null;
        try { return Db.Cheques().NumberProblem(bookId, n, _existing?.Id); }
        catch (Exception ex) { return ex.Message; }
    }

    public void FocusPayee() => PayeeBox.Focus();
    public void FocusAmount() => AmountBox.Focus();

    // ===== The bank, the book and the number =====

    private long? BookId => _existing?.BookId ?? Book?.BookId;
    private int? UsualNumber => _existing?.Number ?? Book?.NextNumber;

    private void Book_Changed(object? sender, SelectionChangedEventArgs e)
    {
        ShowBook(Book);
        Changed?.Invoke();
    }

    private void ShowBook(BookChoice? book)
    {
        LeftText.Text = book == null ? "" : $"{book.Left} leaves left";
        LeftChip.IsVisible = book != null;
        _numberTyped = false;
        ShowInBookList(null);
        ShowNumber(book?.NextNumber);
        if (book != null) ShowBank(book.BankName, book.Branch, book.Last4, book.BankAccountId);
        else ShowBank("", null, null, null);
    }

    private void ShowBank(string bankName, string? branch, string? last4, long? accountId)
    {
        BankNameText.Text = bankName;
        BranchText.Text = string.IsNullOrWhiteSpace(branch) ? "" : branch.Trim() + " branch";
        BranchText.IsVisible = BranchText.Text.Length > 0;

        var colours = BankColours.For(bankName);
        BankNameText.Foreground = Brush.Parse(colours.Ink);
        Leaf.BorderBrush = Brush.Parse(colours.Line);
        Leaf.Background = Brush.Parse(colours.Tint);
        _last4 = last4;
        ShowMicr();

        _usualCrossing = CrossingStyles.AcPayee;
        if (accountId is long id)
        {
            if (!UsualCrossings.TryGetValue(id, out var usual))
            {
                try { usual = Db.Templates().Get(id).Layout.DefaultCrossing; }
                catch { usual = CrossingStyles.AcPayee; }
                UsualCrossings[id] = usual;
            }
            _usualCrossing = usual;
        }
        ShowCrossing();
    }

    // The rest of the strip after the cheque number (the number itself is in its own box)
    private void ShowMicr()
    {
        if (MicrText == null) return;
        MicrText.Text = $"⑈   ⑆••••⑆   {(_last4 ?? "").PadLeft(4, '•')}⑈";
    }

    private void SetNumberRules()
    {
        NumberBox.IsReadOnly = !_canChangeNumber;
        NumberBox.Focusable = _canChangeNumber;
        ToolTip.SetTip(NumberBox, _canChangeNumber
            ? "Click and type another free number from this book (like an invoice number in QuickBooks)"
            : "The next leaf of the book. Only the Admin can change it.");
        // A dashed box and a pencil show that it can be changed
        NumberFrame.IsVisible = _canChangeNumber;
        NumberPencil.IsVisible = _canChangeNumber;
    }

    private void ShowNumber(int? number)
    {
        var was = _filling;
        _filling = true;
        NumberBox.Text = number?.ToString("D6", CultureInfo.InvariantCulture) ?? "";
        _filling = was;
        _numberTyped = false;
        NumberHint.IsVisible = false;
        ShowMicr();
    }

    private int? TypedNumber()
        => int.TryParse((NumberBox.Text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    private void Number_Changed(object? sender, TextChangedEventArgs e)
    {
        if (_filling || NumberHint == null) return;
        _numberTyped = true;
        ShowMicr();
        Changed?.Invoke();
        var n = TypedNumber();
        if (n == null || n == UsualNumber)
        {
            ShowInBookList(null);
            NumberHint.IsVisible = n == null;
            NumberHint.Text = "Type the number printed on the cheque leaf (digits only).";
            return;
        }
        ShowInBookList(n);
        var problem = NumberProblem();
        NumberHint.Text = problem != null
            ? "⚠  " + problem
            : $"✓  No. {n:D6} is free. Any numbers skipped before it stay free and are used for the next cheques.";
        NumberHint.IsVisible = true;
        if (problem != null) ShowInBookList(n, usable: false);
    }

    private void Number_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (TypedNumber() is int n) NumberBox.Text = n.ToString("D6", CultureInfo.InvariantCulture);
        else ShowNumber(UsualNumber);
    }

    private void ShowInBookList(int? number, bool usable = true)
    {
        if (BookCombo.ItemsSource is not IEnumerable<BookChoice> books) return;
        foreach (var b in books)
        {
            var mine = ReferenceEquals(b, BookCombo.SelectedItem);
            b.ChosenNumber = mine ? number : null;
            b.ChosenUsable = !mine || usable;
        }
    }

    // ===== The crossing: click it on the leaf to choose =====

    private void Crossing_Click(object? sender, RoutedEventArgs e)
    {
        var shown = _crossing ?? _usualCrossing;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var style in CrossingStyles.All)
        {
            var item = new MenuItem
            {
                Header = (style == shown ? "✓  " : "     ") + CrossingStyles.Label(style) + (style == _usualCrossing ? "  (usual)" : "")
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
        menu.ShowAt(CrossingButton);
    }

    private void ShowCrossing()
    {
        if (CrossingMark == null) return;
        var style = _crossing ?? _usualCrossing;
        var none = style == CrossingStyles.None;
        CrossingMark.IsVisible = !none;
        NoCrossingText.IsVisible = none;
        CrossingText.Text = style switch
        {
            CrossingStyles.AcPayee => "A/C PAYEE ONLY",
            CrossingStyles.AcPayeeNotNegotiable => "A/C PAYEE ONLY · NOT NEG.",
            _ => ""
        };
        CrossingText.FontSize = style == CrossingStyles.AcPayeeNotNegotiable ? 7 : 8.5;
        ToolTip.SetTip(CrossingButton, $"Crossing: {CrossingStyles.Label(style)}. Click to change it for this cheque.");
    }

    // ===== Date boxes: typing moves on to the next box =====

    private void DatePart_Changed(object? sender, TextChangedEventArgs e)
    {
        if (_filling || sender is not TextBox box) return;
        if ((box.Text ?? "").Length == box.MaxLength && box.IsFocused)
        {
            if (box == DayBox) { MonthBox.Focus(); MonthBox.SelectAll(); }
            else if (box == MonthBox) { YearBox.Focus(); YearBox.SelectAll(); }
        }
        Changed?.Invoke();
    }

    private void Calendar_Picked(object? sender, SelectionChangedEventArgs e)
    {
        if (DateCalendar.SelectedDate is not DateTime d) return;
        Date = d;
        // Avalonia does not make a field for a Flyout named inside Button.Flyout, so close it through its button
        CalendarButton.Flyout?.Hide();
        Changed?.Invoke();
    }

    // ===== Payee and amount =====

    private void Payee_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (PayeeBox.Text != AddNewPayee.Name) _typedPayee = PayeeBox.Text ?? "";
        if (!_filling) Changed?.Invoke();
    }

    private void Payee_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (PayeeBox.SelectedItem == AddNewPayee)
        {
            if (_filling) return;
            var typed = _typedPayee.Trim();
            Avalonia.Threading.Dispatcher.UIThread.Post(() => AddPayee(typed));
            return;
        }
        if (!_filling) Changed?.Invoke();
    }

    // "+ Add new payee…": the payee window with the name typed so far; the new payee is then chosen
    private async void AddPayee(string typed)
    {
        _filling = true;
        PayeeBox.SelectedItem = null;
        PayeeBox.Text = typed;
        _filling = false;
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        var before = _payees.Select(p => p.Id).ToHashSet();
        var win = new PayeeEditWindow(null);
        if (typed.Length > 0) win.NameBox.Text = typed;
        await win.ShowDialog(owner);
        if (win.Saved) LoadPayees(before);
        Changed?.Invoke();
        PayeeBox.Focus();
    }

    private void Amount_Changed(object? sender, TextChangedEventArgs e)
    {
        ShowWords();
        if (!_filling) Changed?.Invoke();
    }

    private void Amount_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (TryAmount(out var cents)) AmountBox.Text = Money.Format(cents);
    }

    private void Amount_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        EnterPressed?.Invoke();
    }

    private void ShowWords()
    {
        if (WordsText == null) return;
        var text = (AmountBox.Text ?? "").Trim();
        if (Money.TryParseCents(text, out var cents) && cents > 0)
        {
            WordsText.Text = AmountInWords.English(cents);
            WordsText.Foreground = Brush.Parse("#101828");
        }
        else
        {
            WordsText.Text = text.Length == 0 ? "The amount in words appears here" : "That is not a valid amount, for example 1,250.50";
            WordsText.Foreground = Brush.Parse(text.Length == 0 ? "#667085" : "#B42318");
        }
    }
}
