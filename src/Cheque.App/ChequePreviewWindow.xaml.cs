using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

// The one screen for printing a cheque: it shows the cheque as it will print (like the print preview in
// QuickBooks), with the choices beside it and the Print button right there. After a real print it asks,
// on the same screen, whether the cheque came out right.
public partial class ChequePreviewWindow : Window
{
    private readonly ChequeRow _cheque;
    private readonly ChequeTemplate _template;
    private bool _ready;
    private bool _reprint;                       // printing an already printed cheque again on the same leaf
    private bool _viewOnly;                      // a printed or void cheque, just being looked at

    private string? _lastPrinter;
    private PrintOptions? _printedOptions;
    private bool _awaitingAnswer;                // a real print was sent and the person has not said how it went

    private double _baseOffsetX, _baseOffsetY;   // the layout's own printer shift
    private double _bookX, _bookY;               // extra shift for this cheque book
    private double _savedBookX, _savedBookY;
    private const double Step = 0.5;

    // What happened here, for the page that opened this window
    public bool WantsEdit { get; private set; }
    public bool WantsVoid { get; private set; }

    public ChequePreviewWindow(ChequeRow cheque, bool reprint = false)
    {
        InitializeComponent();
        _cheque = cheque;
        _template = AppDb.Templates().Get(cheque.BankAccountId);
        PrintHelper.WarmUp(_template);            // the printer is ready by the time Print is clicked

        SummaryText.Text = $"Cheque No. {cheque.NumberText}  ·  {cheque.PayeeText}  ·  " +
                           $"{Money.Currency} {cheque.AmountText}  ·  {cheque.DateText}  ·  {cheque.BankText}";
        StatusText.Text = cheque.StatusText;
        LeafHint.Text = $"Put leaf No. {cheque.NumberText} in the printer.";
        if (cheque.PrintSentAt != null) EditButton.Visibility = Visibility.Collapsed;   // already sent: locked

        // The choices, starting from the layout's usual ones
        var fields = _template.Layout.Fields;
        CrossingPanel.Visibility = fields.Any(f => f.Key == FieldKeys.Crossing && f.Enabled) ? Visibility.Visible : Visibility.Collapsed;
        WordsPanel.Visibility = fields.Any(f => f.Key == FieldKeys.Words && f.Enabled) ? Visibility.Visible : Visibility.Collapsed;
        BearerCheck.Visibility = fields.Any(f => f.Key == FieldKeys.Bearer && f.Enabled) ? Visibility.Visible : Visibility.Collapsed;
        OptionsPanel.Visibility = CrossingPanel.Visibility == Visibility.Visible || WordsPanel.Visibility == Visibility.Visible ||
                                  BearerCheck.Visibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
        foreach (var style in CrossingStyles.All)
            CrossingCombo.Items.Add(new ComboBoxItem { Content = CrossingStyles.Label(style), Tag = style });
        foreach (var lang in WordsLanguages.All)
            WordsCombo.Items.Add(new ComboBoxItem { Content = WordsLanguages.Label(lang), Tag = lang });
        Select(CrossingCombo, cheque.Crossing ?? _template.Layout.DefaultCrossing);   // as chosen on the leaf
        WordsCombo.SelectedIndex = 0;
        BearerCheck.IsChecked = _template.Layout.DefaultCancelBearer;

        // Alignment for this cheque book
        _baseOffsetX = _template.OffsetXMm;
        _baseOffsetY = _template.OffsetYMm;
        (_bookX, _bookY) = AppDb.Templates().GetBookShift(cheque.BookId);
        (_savedBookX, _savedBookY) = (_bookX, _bookY);
        ApplyShift();
        try { ExactPageCheck.IsChecked = new SettingsService(AppDb.Open, Session.UserName).ExcelPageSetup(); }
        catch { ExactPageCheck.IsChecked = false; }

        switch (cheque.Status)
        {
            case "PRINTED" when cheque.IsCleared:
                // The bank has paid it: there is nothing left to print
                ShowStamp("CLEARED", Color.FromRgb(0x17, 0x5C, 0xD3));
                UseLastPrintChoices();
                SetViewOnly(null, $"Cleared by the bank on {cheque.ClearDate}. It cannot be printed again.");
                break;

            case "PRINTED" when cheque.IsReturned:
                ShowStamp("RETURNED", Color.FromRgb(0xB4, 0x23, 0x18));
                UseLastPrintChoices();
                SetViewOnly(null, $"Returned by the bank on {cheque.ClearDate}. It cannot be printed again: void it and write a new cheque.");
                break;

            case "PRINTED":
                ShowStamp("PRINTED", Color.FromRgb(0x02, 0x7A, 0x48));
                UseLastPrintChoices();
                if (reprint) EnterReprint();
                else SetViewOnly("Reprint…", "Already printed. Reprint only if the leaf jammed or came out blank.");
                break;

            case "VOID":
                ShowStamp("VOID", Color.FromRgb(0xB4, 0x23, 0x18));
                SetViewOnly(null, "This cheque is void and cannot be printed.");
                break;
        }

        ApplyApprovalState();

        if (_template.Id == 0 && !_viewOnly)
        {
            NoLayoutBanner.Visibility = Visibility.Visible;
            PrintButton.IsEnabled = false;
        }

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.P && Keyboard.Modifiers == ModifierKeys.Control && PrintButton.IsVisible && PrintButton.IsEnabled
                && AskOverlay.Visibility != Visibility.Visible)
            {
                Print_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
        };

        _ready = true;
        Loaded += (_, _) => Render();
    }

    // ===== Modes =====

    // A printed or void cheque: look only. A printed one can switch to reprint here.
    private void SetViewOnly(string? buttonText, string hint)
    {
        _viewOnly = true;
        EditButton.Visibility = Visibility.Collapsed;
        TestButton.Visibility = Visibility.Collapsed;
        AlignSection.Visibility = Visibility.Collapsed;
        OptionsPanel.IsEnabled = false;
        LeafHint.Text = hint;
        if (buttonText == null) PrintButton.Visibility = Visibility.Collapsed;
        else PrintButtonText.Text = buttonText;
    }

    private void EnterReprint()
    {
        _viewOnly = false;
        _reprint = true;
        TitleText.Text = Title = "Reprint cheque";
        ReprintPanel.Visibility = Visibility.Visible;
        AlignSection.Visibility = Visibility.Visible;
        OptionsPanel.IsEnabled = true;
        EditButton.Visibility = Visibility.Collapsed;
        TestButton.Visibility = Visibility.Collapsed;      // no unrecorded copies of a printed cheque
        PrintButtonText.Text = "Reprint on cheque";
        LeafHint.Text = $"Put the same leaf, No. {_cheque.NumberText}, back in the printer.";
        AskTitle.Text = "Did the reprint come out correctly?";
        AskHint.Text = "The reprint is already recorded in the activity log. Choose Yes if the cheque is now clear and correct.";
        if (_template.Id == 0)
        {
            NoLayoutBanner.Visibility = Visibility.Visible;
            PrintButton.IsEnabled = false;
        }
        ReasonBox.Focus();
    }

    private void UseLastPrintChoices()
    {
        try
        {
            if (AppDb.Cheques().LastPrintOptions(_cheque.Id) is not PrintOptions last) return;
            Select(CrossingCombo, last.Crossing);
            Select(WordsCombo, last.WordsLanguage);
            BearerCheck.IsChecked = last.CancelBearer;
        }
        catch { /* the layout's usual choices stay */ }
    }

    // ===== Drawing =====

    private static void Select(ComboBox box, string? tag)
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == tag);
        if (item != null) box.SelectedItem = item;
        else if (box.SelectedIndex < 0 && box.Items.Count > 0) box.SelectedIndex = 0;
    }

    private void ShowStamp(string text, Color color)
    {
        StampText.Text = text;
        StampText.Foreground = new SolidColorBrush(color);
        Stamp.BorderBrush = new SolidColorBrush(color);
        Stamp.Visibility = Visibility.Visible;
    }

    private PrintOptions Options() => new()
    {
        Crossing = CrossingPanel.Visibility == Visibility.Visible
            ? (CrossingCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? CrossingStyles.AcPayee
            : CrossingStyles.None,                       // no crossing field on this layout: nothing is crossed
        CancelBearer = BearerCheck.Visibility == Visibility.Visible && BearerCheck.IsChecked == true,
        WordsLanguage = WordsPanel.Visibility == Visibility.Visible
            ? (WordsCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? WordsLanguages.English
            : WordsLanguages.English
    };

    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready && IsLoaded) Render();
    }

    private void Render()
    {
        try
        {
            ChequeImage.Source = ChequeRenderer.Preview(_template, _cheque, Options());   // without the printer shift
        }
        catch (Exception ex)
        {
            ChequeImage.Source = null;
            ShowError("The preview could not be drawn: " + ex.Message);
        }

        var notes = new List<string>();
        try { notes.AddRange(ChequeRenderer.FitProblems(_template, _cheque, Options())); }
        catch { /* only a help */ }
        if (_cheque.Status == "DRAFT" &&
            DateTime.TryParse(_cheque.ChequeDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) &&
            date.Date < DateTime.Today.AddDays(-180))
            notes.Add("The cheque date is more than 6 months ago, so a bank will refuse this cheque. Void it and write a new one.");

        WarningText.Text = string.Join("\n", notes.Select(n => "• " + n));
        WarningBanner.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyZoom();
    }

    private void Zoom_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) ApplyZoom();
    }

    private void Desk_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsLoaded) ApplyZoom();
    }

    private void ApplyZoom()
    {
        var w = Math.Max(1, _template.WidthMm) * ChequeRenderer.MmToDip;
        var h = Math.Max(1, _template.HeightMm) * ChequeRenderer.MmToDip;
        var chosen = double.TryParse((ZoomCombo.SelectedItem as ComboBoxItem)?.Tag as string,
                                     NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ? z : 0;
        var zoom = chosen > 0
            ? chosen
            : Math.Clamp(Math.Min((Desk.ActualWidth - 100) / w, (Desk.ActualHeight - 100) / h), 0.3, 3);   // fit

        Paper.Width = w * zoom;
        Paper.Height = h * zoom;
        StampText.FontSize = Math.Max(14, 30 * zoom);
        SizeText.Text = $"{_template.WidthMm:0.#} × {_template.HeightMm:0.#} mm  ·  {zoom * 100:0} %";
    }

    // ===== Alignment =====

    private void AlignToggle_Click(object sender, RoutedEventArgs e)
    {
        var open = AlignPanel.Visibility != Visibility.Visible;
        AlignPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        AlignArrow.Text = open ? "" : "";
    }

    private void ApplyShift()
    {
        _bookX = Math.Round(Math.Clamp(_bookX, -TemplateService.MaxBookShiftMm, TemplateService.MaxBookShiftMm), 1);
        _bookY = Math.Round(Math.Clamp(_bookY, -TemplateService.MaxBookShiftMm, TemplateService.MaxBookShiftMm), 1);
        _template.OffsetXMm = _baseOffsetX + _bookX;
        _template.OffsetYMm = _baseOffsetY + _bookY;
        ShiftText.Text = $"{_bookX:+0.0;-0.0;0.0} mm across, {_bookY:+0.0;-0.0;0.0} mm down";
        if (_bookX != 0 || _bookY != 0) AlignPanel.Visibility = Visibility.Visible;   // a shift in use is shown
    }

    private void Nudge(double dx, double dy) { _bookX += dx; _bookY += dy; ApplyShift(); }
    private void NudgeLeft_Click(object s, RoutedEventArgs e) => Nudge(-Step, 0);
    private void NudgeRight_Click(object s, RoutedEventArgs e) => Nudge(Step, 0);
    private void NudgeUp_Click(object s, RoutedEventArgs e) => Nudge(0, -Step);
    private void NudgeDown_Click(object s, RoutedEventArgs e) => Nudge(0, Step);
    private void NudgeReset_Click(object s, RoutedEventArgs e) { _bookX = 0; _bookY = 0; ApplyShift(); }

    // Keeps the book's alignment as soon as something has been printed with it
    private void KeepBookShift()
    {
        if (_bookX == _savedBookX && _bookY == _savedBookY) return;
        try
        {
            AppDb.Templates().SaveBookShift(_cheque.BookId, _bookX, _bookY);
            (_savedBookX, _savedBookY) = (_bookX, _bookY);
        }
        catch (Exception ex) { ShowError("Could not save the alignment of this cheque book: " + ex.Message); }
    }

    private void ExactPage_Click(object sender, RoutedEventArgs e)
    {
        try { new SettingsService(AppDb.Open, Session.UserName).SaveExcelPageSetup(ExactPageCheck.IsChecked == true); }
        catch (Exception ex) { ShowError("Could not save this choice: " + ex.Message); }
    }

    // ===== Messages =====

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void ShowStatus(string text)
    {
        StatusLine.Text = text;
        StatusLine.Visibility = Visibility.Visible;
    }

    private static string Sent() => PrintHelper.LastSettings == null ? "" : "\nSent as: " + PrintHelper.LastSettings;
    private static string Recorded(string printer) => PrintHelper.LastSettings ?? printer;
    private long? TemplateId() => _template.Id == 0 ? null : _template.Id;

    // ===== Printing =====

    // A large cheque not approved yet: nothing may be printed, not even a test page.
    // The Admin can approve it here ("Approve and print"); anyone else waits for the Admin.
    private void ApplyApprovalState()
    {
        if (_cheque.Status != "DRAFT" || !_cheque.NeedsApproval) return;
        TestButton.IsEnabled = false;
        if (Perms.Can(Permissions.ChequeApprove) && !MyOwnCheque)
        {
            PrintButtonText.Text = "Approve and print";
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

    // Before anything goes to the printer: a cheque needing approval is stopped here, not after printing
    private bool MayPrint()
    {
        try
        {
            AppDb.Cheques().CheckCanPrint(_cheque.Id);
            return true;
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            return false;
        }
    }

    private void Test_Click(object sender, RoutedEventArgs e)
    {
        if (_reprint || _viewOnly) return;     // a printed cheque gets no unrecorded copies
        if (!Perms.Check(Permissions.ChequePrint, this)) return;
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (!MayPrint()) return;
        try
        {
            var printer = PrintHelper.Print(ChequeRenderer.PrintPage(_template, _cheque, true, Options()),
                                            $"Test of cheque {_cheque.NumberText}", _template);
            if (printer == null) return;

            AppDb.Cheques().LogTestPrint(_cheque.Id, Recorded(printer), TemplateId());
            KeepBookShift();
            ShowStatus($"Test page sent to {printer}. Hold it against the cheque leaf to check." +
                       (PrintHelper.LastNote == null ? "" : " " + PrintHelper.LastNote));
        }
        catch (Exception ex) { ShowError("Could not print: " + ex.Message); }
    }

    private void Ruler_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        try
        {
            var printer = PrintHelper.Print(ChequeRenderer.CalibrationPage(_template), "Alignment ruler", _template);
            if (printer == null) return;
            KeepBookShift();
            ShowStatus($"Ruler sent to {printer}. On a spoiled leaf: if the outline sits 2 mm right of the leaf's edge, " +
                       "press ◀ four times, then print the ruler again." +
                       (PrintHelper.LastNote == null ? "" : " " + PrintHelper.LastNote));
        }
        catch (Exception ex) { ShowError("Could not print: " + ex.Message); }
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;

        if (_viewOnly)
        {
            // "Reprint…": switch this screen to reprint (never once cleared or returned)
            if (_cheque.CanReprint && Perms.Check(Permissions.ChequeReprint, this)) EnterReprint();
            return;
        }
        if (!Perms.Check(_reprint ? Permissions.ChequeReprint : Permissions.ChequePrint, this)) return;

        var reason = ReasonBox.Text.Trim();
        if (_reprint && reason.Length == 0)
        {
            ShowError("Please say why you are printing this cheque again.");
            ReasonBox.Focus();
            return;
        }

        if (!_reprint)
        {
            // A large cheque: the Admin approves it here first (recorded), anyone else is stopped
            if (_cheque.NeedsApproval && Perms.Can(Permissions.ChequeApprove) && !MyOwnCheque)
            {
                if (MessageBox.Show(this,
                        $"Cheque No. {_cheque.NumberText} ({Money.Currency} {_cheque.AmountText}) is above the approval limit.\n\n" +
                        $"Written by {_cheque.CreatedBy}. Approve it and print?",
                        "Approve and print", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
                try
                {
                    AppDb.Cheques().Approve(_cheque.Id);
                    _cheque.NeedsApproval = false;
                    _cheque.ApprovedBy = Session.UserName;
                    PrintButtonText.Text = "Print on cheque";
                    TestButton.IsEnabled = true;
                }
                catch (Exception ex) { ShowError(ex.Message); return; }
            }
            if (!MayPrint()) return;                                  // checked again in the database, before the printer
        }

        try
        {
            var options = Options();
            var printer = PrintHelper.Print(ChequeRenderer.PrintPage(_template, _cheque, false, options),
                                            $"Cheque {_cheque.NumberText}", _template, realCheque: true);
            if (printer == null)                                      // cancelled, or stopped because the settings changed
            {
                if (PrintHelper.LastNote != null) ShowStatus(PrintHelper.LastNote);
                return;
            }

            _lastPrinter = Recorded(printer);
            _printedOptions = options;
            _awaitingAnswer = true;                                   // the leaf may already be printed

            // Recorded now, whatever the answer will be: the leaf may already be a good cheque
            if (!_reprint)
            {
                try
                {
                    AppDb.Cheques().LogPrintSent(_cheque.Id, _lastPrinter, TemplateId(), options);
                    _cheque.PrintSentAt ??= DateTime.UtcNow.ToString("o");
                    EditButton.Visibility = Visibility.Collapsed;
                }
                catch (Exception ex) { ShowError("The cheque was sent but could not be recorded: " + ex.Message); }
            }
            SentText.Text = Sent().Trim();
            ShowAsk(PanelAsk);
            KeepBookShift();

            // A reprint is recorded at once: whatever the answer, the leaf may now be a good cheque
            if (_reprint)
            {
                try { AppDb.Cheques().LogReprint(_cheque.Id, _lastPrinter, TemplateId(), options, reason); }
                catch (Exception ex) { ShowError("The reprint was sent but could not be recorded: " + ex.Message); }
            }
        }
        catch (Exception ex) { ShowError("Could not print: " + ex.Message); }
    }

    private void ShowAsk(UIElement? panel)
    {
        AskOverlay.Visibility = panel == null ? Visibility.Collapsed : Visibility.Visible;
        PanelAsk.Visibility = panel == PanelAsk ? Visibility.Visible : Visibility.Collapsed;
        PanelNo.Visibility = panel == PanelNo ? Visibility.Visible : Visibility.Collapsed;
        ActionBar.IsEnabled = panel == null;
    }

    private void Yes_Click(object sender, RoutedEventArgs e)
    {
        PrintHelper.MarkGood(_template);       // these print settings worked: the next cheques start from them
        if (_reprint)                          // already recorded when it was sent
        {
            _awaitingAnswer = false;
            DialogResult = true;
            return;
        }

        try
        {
            AppDb.Cheques().MarkPrinted(_cheque.Id, _lastPrinter, TemplateId(), _printedOptions);
            _awaitingAnswer = false;
            DialogResult = true;
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void No_Click(object sender, RoutedEventArgs e) => ShowAsk(PanelNo);

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        _awaitingAnswer = false;
        StatusLine.Visibility = Visibility.Collapsed;
        ShowAsk(null);
    }

    private void Spoiled_Click(object sender, RoutedEventArgs e)
    {
        _awaitingAnswer = false;
        WantsVoid = true;
        DialogResult = false;
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_cheque.PrintSentAt != null) return;     // sent to the printer: it can only be printed again or voided
        if (!Perms.Check(Permissions.ChequeWrite, this)) return;
        WantsEdit = true;
        DialogResult = true;
    }

    // A real cheque may already be printed: do not let the window close until the person answers
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_awaitingAnswer) return;
        e.Cancel = true;
        MessageBox.Show(this, "You have sent this cheque to the printer. Please say whether it printed correctly " +
                        "(Yes or No) before closing, so the system matches the paper cheque.",
                        "Cheque System", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
