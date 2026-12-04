using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Cheque.Core;
using Cheque.Data;
using Cheque.Mac.Printing;

namespace Cheque.Mac.Views;

// One screen to see the cheque and print it (like the print preview on Windows): choices, alignment, test,
// ruler, print, and "did it print correctly?". A real print is recorded as soon as it is sent.
public partial class PrintChequeWindow : Window
{
    private readonly ChequeRow _cheque;
    private readonly ChequeTemplate _template;
    private readonly PrintSettings _settings;
    private readonly double _baseX, _baseY;          // the layout's printer shift plus this cheque book's shift
    private bool _reprint;
    private bool _viewOnly;
    private bool _ready;
    private bool _awaitingAnswer;                    // a real print was sent and nobody has said how it went
    private string? _lastPrinter;
    private string? _pendingSettings;
    private PrintOptions? _printedOptions;

    public bool WantsVoid { get; private set; }
    public bool WantsEdit { get; private set; }
    public bool Printed { get; private set; }

    public PrintChequeWindow() : this(new ChequeRow()) { }

    public PrintChequeWindow(ChequeRow cheque, bool reprint = false)
    {
        InitializeComponent();
        _cheque = cheque;
        _template = Db.Templates().Get(cheque.BankAccountId);
        _settings = PrintSettings.Load(cheque.BankAccountId);

        SummaryText.Text = $"Cheque No. {cheque.NumberText}  ·  {cheque.PayeeText}  ·  {Money.Currency} {cheque.AmountText}  ·  " +
                           $"{cheque.DateText}  ·  {cheque.BankText}";
        StatusChipText.Text = cheque.StatusText;
        LeafHint.Text = $"Put leaf No. {cheque.NumberText} in the printer.";
        if (cheque.PrintSentAt != null) EditButton.IsVisible = false;          // already sent: locked

        // Choices, starting from the layout's usual ones
        var fields = _template.Layout.Fields;
        CrossingPanel.IsVisible = fields.Any(f => f.Key == FieldKeys.Crossing && f.Enabled);
        BearerCheck.IsVisible = fields.Any(f => f.Key == FieldKeys.Bearer && f.Enabled);
        WordsNote.IsVisible = fields.Any(f => f.Key == FieldKeys.Words && f.Enabled);
        CrossingCombo.ItemsSource = CrossingStyles.All.Select(CrossingStyles.Label).ToList();
        CrossingCombo.SelectedIndex = Math.Max(0, Array.IndexOf(CrossingStyles.All, cheque.Crossing ?? _template.Layout.DefaultCrossing));   // as chosen on the leaf
        BearerCheck.IsChecked = _template.Layout.DefaultCancelBearer;

        // Where it prints
        (double bookX, double bookY) = (0, 0);
        try { (bookX, bookY) = Db.Templates().GetBookShift(cheque.BookId); } catch { /* no book shift */ }
        _baseX = _template.OffsetXMm + bookX;
        _baseY = _template.OffsetYMm + bookY;
        ApplyShift();
        LoadPrinters();
        ExactRadio.IsChecked = _settings.ExactPage;
        A4Radio.IsChecked = !_settings.ExactPage;
        FeedText.Text = FeedModes.Label(_template.Layout.FeedRotation) +
                        (_template.Layout.FeedRotation == 0 ? "" : $" ({_template.Layout.FeedGuide} paper guide)") +
                        ". Change it in the layout.";

        switch (cheque.Status)
        {
            case "PRINTED" when cheque.IsCleared:
                // The bank has paid it: there is nothing left to print
                Preview.Stamp = "CLEARED";
                Preview.StampColor = Color.Parse("#175CD3");
                UseLastPrintChoices();
                SetViewOnly(null, $"Cleared by the bank on {cheque.ClearDate}. It cannot be printed again.");
                break;
            case "PRINTED" when cheque.IsReturned:
                Preview.Stamp = "RETURNED";
                Preview.StampColor = Color.Parse("#B42318");
                UseLastPrintChoices();
                SetViewOnly(null, $"Returned by the bank on {cheque.ClearDate}. It cannot be printed again: void it and write a new cheque.");
                break;
            case "PRINTED":
                Preview.Stamp = "PRINTED";
                Preview.StampColor = Color.Parse("#027A48");
                UseLastPrintChoices();
                if (reprint) EnterReprint();
                else SetViewOnly("Reprint…", "Already printed. Reprint only if the leaf jammed or came out blank.");
                break;
            case "VOID":
                Preview.Stamp = "VOID";
                Preview.StampColor = Color.Parse("#B42318");
                SetViewOnly(null, "This cheque is void and cannot be printed.");
                break;
        }

        ApplyApprovalState();

        if (_template.Id == 0 && !_viewOnly)
        {
            NoLayoutBanner.IsVisible = true;
            PrintButton.IsEnabled = false;
        }

        Closing += Window_Closing;
        _ready = true;
        Refresh();
    }

    // ===== Modes =====

    // A large cheque not approved yet: nothing may be printed, not even a test page.
    // The Admin can approve it here ("Approve and print"); anyone else waits for the Admin.
    private void ApplyApprovalState()
    {
        if (_cheque.Status != "DRAFT" || !_cheque.NeedsApproval) return;
        TestButton.IsEnabled = false;
        StatusChip.Background = Brush.Parse("#FEF0C7");
        StatusChipText.Foreground = Brush.Parse("#93370D");
        if (Perms.Can(Cheque.Core.Permissions.ChequeApprove) && !MyOwnCheque)
        {
            PrintButton.Content = "Approve and print";
            LeafHint.Text = "Above the approval limit. Approving it is recorded in the activity log.";
        }
        else
        {
            PrintButton.IsEnabled = false;
            LeafHint.Text = "Above the approval limit: waiting for the Admin's approval. It cannot be printed or test-printed until then.";
        }
    }

    // Someone who may approve still cannot approve a cheque they wrote themselves (the Admin can)
    private bool MyOwnCheque => !Session.IsAdmin && string.Equals(_cheque.CreatedBy, Session.UserName, StringComparison.OrdinalIgnoreCase);

    // Before anything goes to the printer: a cheque needing approval is stopped here, not after printing.
    // Read fresh from the database, so an approval given on another computer counts too.
    private bool MayPrint()
    {
        try
        {
            Db.Cheques().CheckCanPrint(_cheque.Id);
            return true;
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            return false;
        }
    }

    private void SetViewOnly(string? buttonText, string hint)
    {
        _viewOnly = true;
        EditButton.IsVisible = false;
        TestButton.IsVisible = false;
        RulerButton.IsVisible = false;
        ChoicesPanel.IsEnabled = false;
        LeafHint.Text = hint;
        if (buttonText == null) PrintButton.IsVisible = false;
        else PrintButton.Content = buttonText;
    }

    private void EnterReprint()
    {
        _viewOnly = false;
        _reprint = true;
        Title = TitleText.Text = "Reprint cheque";
        ReprintPanel.IsVisible = true;
        ChoicesPanel.IsEnabled = true;
        RulerButton.IsVisible = true;
        EditButton.IsVisible = false;
        TestButton.IsVisible = false;          // no unrecorded copies of a printed cheque
        PrintButton.Content = "Reprint on cheque";
        LeafHint.Text = $"Put the same leaf, No. {_cheque.NumberText}, back in the printer the same way as before.";
        AskTitle.Text = "Did the reprint come out correctly?";
        AskHint.Text = "The reprint is already recorded in the activity log. Choose Yes if the cheque is now clear and correct.";
        ReasonBox.Focus();
    }

    // A reprint uses the same choices as the first print, so the leaf comes out the same
    private void UseLastPrintChoices()
    {
        try
        {
            var last = Db.Cheques().LastPrintOptions(_cheque.Id);
            if (last == null) return;
            CrossingCombo.SelectedIndex = Math.Max(0, Array.IndexOf(CrossingStyles.All, last.Crossing));
            BearerCheck.IsChecked = last.CancelBearer;
            if (last.WordsLanguage != WordsLanguages.English)
                WordsNote.Text = $"This cheque was printed with the amount in {last.WordsLanguage} on Windows. " +
                                 "A Mac prints the words in English, so reprint it from a Windows PC.";
        }
        catch { /* the layout's usual choices stay */ }
    }

    private PrintOptions CurrentOptions() => new()
    {
        Crossing = CrossingPanel.IsVisible
            ? CrossingStyles.All[Math.Max(0, CrossingCombo.SelectedIndex)]
            : CrossingStyles.None,
        CancelBearer = BearerCheck.IsVisible && BearerCheck.IsChecked == true,
        WordsLanguage = WordsLanguages.English
    };

    // ===== Showing it =====

    private void Refresh()
    {
        if (!_ready) return;
        Preview.Show(_template, _cheque, CurrentOptions());

        var notes = new List<string>();
        try { notes.AddRange(ChequeArt.FitProblems(_template, _cheque, CurrentOptions())); }
        catch { /* the warning is a help only */ }
        if (_cheque.Status == "DRAFT" &&
            DateTime.TryParse(_cheque.ChequeDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) &&
            date.Date < DateTime.Today.AddDays(-180))
            notes.Add("The cheque date is more than 6 months ago, so a bank will refuse this cheque. Void it and write a new one.");
        WarningText.Text = string.Join("\n", notes.Select(n => "\u2022 " + n));
        WarningBanner.IsVisible = notes.Count > 0;
    }

    private void Options_Changed(object? sender, RoutedEventArgs e) => Refresh();

    private void ShowStatus(string text)
    {
        StatusText.Text = text;
        StatusText.IsVisible = true;
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    // ===== Printer and paper =====

    private void LoadPrinters()
    {
        var (printers, def) = MacPrinting.ListPrinters();
        PrinterBox.ItemsSource = printers;
        PrinterBox.SelectedItem = _settings.Printer != null && printers.Contains(_settings.Printer) ? _settings.Printer
                                : def != null && printers.Contains(def) ? def
                                : printers.FirstOrDefault();
        if (printers.Count == 0)
            ShowStatus(MacPrinting.Available
                ? "No printers were found. Add the printer in System Settings › Printers & Scanners, then click Refresh."
                : "On Windows this screen opens the PDF instead of printing (for testing). Printing works on a Mac.");
    }

    private void RefreshPrinters_Click(object? sender, RoutedEventArgs e) => LoadPrinters();

    private void Printer_Changed(object? sender, SelectionChangedEventArgs e) { }

    private void Paper_Changed(object? sender, RoutedEventArgs e) { }

    private string? ChosenPrinter() => PrinterBox.SelectedItem as string;

    // ===== Alignment (this Mac) =====

    private const double Step = 0.5;

    private void ApplyShift()
    {
        _settings.ShiftXMm = Math.Round(Math.Clamp(_settings.ShiftXMm, -PrintSettings.MaxShiftMm, PrintSettings.MaxShiftMm), 1);
        _settings.ShiftYMm = Math.Round(Math.Clamp(_settings.ShiftYMm, -PrintSettings.MaxShiftMm, PrintSettings.MaxShiftMm), 1);
        _template.OffsetXMm = _baseX + _settings.ShiftXMm;
        _template.OffsetYMm = _baseY + _settings.ShiftYMm;
        ShiftText.Text = string.Format(CultureInfo.InvariantCulture, "{0:+0.0;-0.0;0.0} mm across, {1:+0.0;-0.0;0.0} mm down",
                                       _settings.ShiftXMm, _settings.ShiftYMm);
    }

    private void Nudge(double dx, double dy)
    {
        _settings.ShiftXMm += dx;
        _settings.ShiftYMm += dy;
        ApplyShift();
    }

    private void NudgeLeft_Click(object? s, RoutedEventArgs e) => Nudge(-Step, 0);
    private void NudgeRight_Click(object? s, RoutedEventArgs e) => Nudge(Step, 0);
    private void NudgeUp_Click(object? s, RoutedEventArgs e) => Nudge(0, -Step);
    private void NudgeDown_Click(object? s, RoutedEventArgs e) => Nudge(0, Step);
    private void NudgeReset_Click(object? s, RoutedEventArgs e) { _settings.ShiftXMm = 0; _settings.ShiftYMm = 0; ApplyShift(); }

    // The printer, paper and alignment are kept as soon as something is printed with them
    private void KeepSettings()
    {
        _settings.Printer = ChosenPrinter() ?? _settings.Printer;
        _settings.ExactPage = ExactRadio.IsChecked == true;
        _settings.Save(_cheque.BankAccountId);
    }

    // ===== Sending to the printer =====

    // Makes the PDF and sends it. Returns the printer's name and how it was sent, or null when it failed.
    private async Task<(string Printer, string Settings)?> Send(string title, Action<IChequeCanvas> draw)
    {
        ErrorBanner.IsVisible = false;
        var printer = ChosenPrinter();
        if (MacPrinting.Available && printer == null)
        {
            ShowError("Choose a printer. If it is not in the list, add it in System Settings › Printers & Scanners and click Refresh.");
            return null;
        }

        var exact = ExactRadio.IsChecked == true;
        var page = ChequePdf.Make(_template, exact, title, draw);
        var result = await Task.Run(() => MacPrinting.Print(page.Path, printer ?? "", page.WidthMm, page.HeightMm, exact, title));
        if (!result.Ok)
        {
            ShowError("The printer did not accept the page: " + (result.Output.Length > 0 ? result.Output : result.Command));
            return null;
        }
        var name = printer ?? "PDF (Windows test)";
        return (name, $"{name}; {page.Placed}");
    }

    private async void Test_Click(object? sender, RoutedEventArgs e)
    {
        if (_reprint || _viewOnly) return;
        if (!Perms.Allowed(Cheque.Core.Permissions.ChequePrint, this)) return;
        ErrorBanner.IsVisible = false;
        if (!MayPrint()) return;
        try
        {
            var options = CurrentOptions();
            var sent = await Send($"Test of cheque {_cheque.NumberText}", c => ChequeArt.DrawCheque(c, _template, _cheque, true, options));
            if (sent is not { } s) return;
            if (_cheque.Status == "DRAFT")
            {
                try { Db.Cheques().LogTestPrint(_cheque.Id, s.Printer, TemplateId()); }
                catch { /* the test page is printed either way */ }
            }
            KeepSettings();
            ShowStatus($"Test page sent to {s.Printer}. Hold it against a real cheque leaf to check the positions.\nSent as: {s.Settings}");
        }
        catch (Exception ex) { ShowError("Could not print: " + ex.Message); }
    }

    private async void Ruler_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var sent = await Send("Alignment ruler", c => ChequeArt.DrawRuler(c, _template));
            if (sent is not { } s) return;
            KeepSettings();
            ShowStatus($"Ruler sent to {s.Printer}. On a spoiled leaf fed like a cheque: if the printed outline sits 2 mm to the right " +
                       "of the leaf's edge, press ◀ four times (0.5 mm each), then print the ruler again to check.\nSent as: " + s.Settings);
        }
        catch (Exception ex) { ShowError("Could not print: " + ex.Message); }
    }

    private long? TemplateId() => _template.Id == 0 ? null : _template.Id;

    private async void Print_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        if (_viewOnly)
        {
            if (_cheque.Status == "PRINTED" && !_cheque.ByHand && Perms.Allowed(Cheque.Core.Permissions.ChequeReprint, this)) EnterReprint();         // "Reprint…" switches this screen to reprint
            return;
        }
        if (!Perms.Allowed(_reprint ? Cheque.Core.Permissions.ChequeReprint : Cheque.Core.Permissions.ChequePrint, this)) return;

        var reason = (ReasonBox.Text ?? "").Trim();
        if (_reprint && reason.Length == 0)
        {
            ShowError("Please say why you are printing this cheque again.");
            ReasonBox.Focus();
            return;
        }

        if (!_reprint)
        {
            // A large cheque: the Admin approves it here first (recorded), anyone else is stopped
            if (_cheque.NeedsApproval && Perms.Can(Cheque.Core.Permissions.ChequeApprove) && !MyOwnCheque)
            {
                if (!await Dialogs.YesNo(this,
                        $"Cheque No. {_cheque.NumberText} ({Money.Currency} {_cheque.AmountText}) is above the approval limit.\n\n" +
                        $"Written by {_cheque.CreatedBy}. Approve it and print?", "Approve and print"))
                    return;
                try
                {
                    Db.Cheques().Approve(_cheque.Id);
                    _cheque.NeedsApproval = false;
                    _cheque.ApprovedBy = Session.UserName;
                    PrintButton.Content = "Print on cheque";
                    TestButton.IsEnabled = true;
                    StatusChipText.Text = _cheque.StatusText;
                }
                catch (Exception ex) { ShowError(ex.Message); return; }
            }
            if (!MayPrint()) return;                                  // checked again in the database, before the printer
        }

        try
        {
            // The same printer and paper as the last cheque that came out right, or a warning
            var now = $"{ChosenPrinter() ?? "PDF (Windows test)"}; " +
                      ChequePdf.Describe(_template, ExactRadio.IsChecked == true);
            if (_settings.GoodSettings != null && _settings.GoodSettings != now &&
                !await Dialogs.YesNo(this,
                    "These print settings are not the same as the last cheque that printed correctly from this account.\n\n" +
                    "Last correct print:\n" + _settings.GoodSettings + "\n\nThis print:\n" + now + "\n\n" +
                    "A different printer or paper moves the print on the cheque leaf. Print anyway?",
                    "Print settings changed", warning: true))
                return;

            var options = CurrentOptions();
            PrintButton.IsEnabled = false;
            var sent = await Send($"Cheque {_cheque.NumberText}", c => ChequeArt.DrawCheque(c, _template, _cheque, false, options));
            PrintButton.IsEnabled = true;
            if (sent is not { } s) return;

            _lastPrinter = s.Printer;
            _pendingSettings = s.Settings;
            _printedOptions = options;
            _awaitingAnswer = true;                                  // the leaf may already be printed
            KeepSettings();

            // Recorded now, whatever the answer will be: the leaf may already be a good cheque
            try
            {
                if (_reprint) Db.Cheques().LogReprint(_cheque.Id, _lastPrinter, TemplateId(), options, reason);
                else
                {
                    Db.Cheques().LogPrintSent(_cheque.Id, _lastPrinter, TemplateId(), options);
                    _cheque.PrintSentAt ??= DateTime.UtcNow.ToString("o");
                    EditButton.IsVisible = false;
                }
            }
            catch (Exception ex) { ShowError("The cheque was sent but could not be recorded: " + ex.Message); }

            SentText.Text = "Sent as: " + s.Settings;
            ShowAsk(PanelAsk);
        }
        catch (Exception ex)
        {
            PrintButton.IsEnabled = true;
            ShowError("Could not print: " + ex.Message);
        }
    }

    // ===== After a real print =====

    private void ShowAsk(Control? panel)
    {
        AskOverlay.IsVisible = panel != null;
        PanelAsk.IsVisible = panel == PanelAsk;
        PanelNo.IsVisible = panel == PanelNo;
    }

    private void Yes_Click(object? sender, RoutedEventArgs e)
    {
        // These settings worked: the next cheques are checked against them
        _settings.GoodSettings = _pendingSettings;
        _settings.Save(_cheque.BankAccountId);

        if (!_reprint)
        {
            try { Db.Cheques().MarkPrinted(_cheque.Id, _lastPrinter, TemplateId(), _printedOptions); }
            catch (Exception ex)
            {
                ShowAsk(null);
                ShowError(ex.Message);
                return;
            }
        }
        _awaitingAnswer = false;
        Printed = true;
        Reminders.SendEmailSoon();                     // payment advice to the payee, when it is turned on
        Close();
    }

    private void No_Click(object? sender, RoutedEventArgs e) => ShowAsk(PanelNo);

    private void Retry_Click(object? sender, RoutedEventArgs e)
    {
        _awaitingAnswer = false;
        StatusText.IsVisible = false;
        ShowAsk(null);
    }

    private void Spoiled_Click(object? sender, RoutedEventArgs e)
    {
        _awaitingAnswer = false;
        WantsVoid = true;
        Close();
    }

    private void Edit_Click(object? sender, RoutedEventArgs e)
    {
        if (_cheque.PrintSentAt != null) return;      // sent to the printer: it can only be printed again or voided
        if (!Perms.Allowed(Cheque.Core.Permissions.ChequeWrite, this)) return;
        WantsEdit = true;
        Close();
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    // A real cheque may already be printed: the window stays open until the person answers
    private async void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (!_awaitingAnswer) return;
        e.Cancel = true;
        ShowAsk(PanelAsk);
        await Dialogs.Info(this, "You have sent this cheque to the printer. Please say whether it printed correctly " +
                                 "(Yes or No) before closing, so the system matches the paper cheque.");
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.P && (e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control)) &&
            PrintButton.IsVisible && PrintButton.IsEnabled && !AskOverlay.IsVisible)
        {
            e.Handled = true;
            Print_Click(this, new RoutedEventArgs());
        }
    }
}
