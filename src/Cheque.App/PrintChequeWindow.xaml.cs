using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class PrintChequeWindow : Window
{
    private readonly ChequeRow _cheque;
    private readonly ChequeTemplate _template;
    private readonly bool _reprint;           // printing an already printed cheque again on the same leaf
    private string? _lastPrinter;
    private PrintOptions? _printedOptions;    // the crossing choices that went to the printer
    private bool _awaitingAnswer;     // a real print was sent and the person has not said how it went
    private double _baseOffsetX, _baseOffsetY;   // the layout's own printer shift
    private double _bookX, _bookY;                // extra shift for this cheque book
    private double _savedBookX, _savedBookY;

    // True when the person says the leaf is spoiled, so the Cheques page should open the void window
    public bool WantsVoid { get; private set; }

    // startOptions: the crossing and words choices made in the print preview, so they carry on to here
    public PrintChequeWindow(ChequeRow cheque, bool reprint = false, PrintOptions? startOptions = null)
    {
        InitializeComponent();
        _cheque = cheque;
        _reprint = reprint;
        _template = AppDb.Templates().Get(cheque.BankAccountId);
        PrintHelper.WarmUp(_template);        // loads the printer driver now, so the first print is quicker

        SummaryText.Text = $"Cheque No. {cheque.NumberText}  \u00B7  {cheque.PayeeText}  \u00B7  " +
                           $"{Money.Currency} {cheque.AmountText}  \u00B7  {cheque.BankText}";
        StepsText.Text = $"Put cheque leaf No. {cheque.NumberText} in the printer. If you are unsure about the " +
                         "alignment, do a test print on plain paper first and hold it against the cheque.";

        // Crossing choice: starts at the layout's usual choice; the person can change it for this cheque
        var hasCrossing = _template.Layout.Fields.Any(f => f.Key == FieldKeys.Crossing && f.Enabled);
        var hasBearer = _template.Layout.Fields.Any(f => f.Key == FieldKeys.Bearer && f.Enabled);
        CrossingPanel.Visibility = hasCrossing ? Visibility.Visible : Visibility.Collapsed;
        BearerCheck.Visibility = hasBearer ? Visibility.Visible : Visibility.Collapsed;
        var hasWords = _template.Layout.Fields.Any(f => f.Key == FieldKeys.Words && f.Enabled);
        WordsPanel.Visibility = hasWords ? Visibility.Visible : Visibility.Collapsed;
        foreach (var lang in WordsLanguages.All)
            WordsCombo.Items.Add(new ComboBoxItem { Content = WordsLanguages.Label(lang), Tag = lang });
        WordsCombo.SelectedIndex = 0;
        OptionsPanel.Visibility = hasCrossing || hasBearer || hasWords ? Visibility.Visible : Visibility.Collapsed;
        foreach (var style in CrossingStyles.All)
            CrossingCombo.Items.Add(new ComboBoxItem { Content = CrossingStyles.Label(style), Tag = style });
        CrossingCombo.SelectedIndex = Math.Max(0, Array.IndexOf(CrossingStyles.All, _template.Layout.DefaultCrossing));
        BearerCheck.IsChecked = _template.Layout.DefaultCancelBearer;
        if (startOptions != null)
        {
            SelectTag(CrossingCombo, startOptions.Crossing);
            SelectTag(WordsCombo, startOptions.WordsLanguage);
            BearerCheck.IsChecked = startOptions.CancelBearer;
        }

        if (reprint && startOptions == null) SetUpReprint();
        else if (reprint) SetUpReprint(keepChoices: true);

        _baseOffsetX = _template.OffsetXMm;
        _baseOffsetY = _template.OffsetYMm;
        (_bookX, _bookY) = AppDb.Templates().GetBookShift(cheque.BookId);
        (_savedBookX, _savedBookY) = (_bookX, _bookY);
        ApplyShift();

        try { ExactPageCheck.IsChecked = new SettingsService(AppDb.Open, Session.UserName).ExcelPageSetup(); }
        catch { ExactPageCheck.IsChecked = false; }

        WordsCombo.SelectionChanged += (_, _) => ShowWarnings();
        ShowWarnings();

        if (_template.Id == 0)
        {
            NoLayoutBanner.Visibility = Visibility.Visible;
            PrintButton.IsEnabled = false;
        }
    }

    // A reprint uses the same choices as the first print, so the leaf comes out the same
    private void SetUpReprint(bool keepChoices = false)
    {
        Title = "Reprint cheque";
        TitleText.Text = "Reprint cheque";
        StepsText.Text = $"Put the same cheque leaf, No. {_cheque.NumberText}, back in the printer the same way as before.";
        ReprintPanel.Visibility = Visibility.Visible;
        TestButton.Visibility = Visibility.Collapsed;      // no unrecorded copies of a printed cheque
        PrintButton.Content = "Reprint on cheque";
        AskTitle.Text = "Did the reprint come out correctly?";
        AskHint.Text = "The reprint is already recorded in the activity log. Choose Yes if the cheque is now clear and correct.";

        if (keepChoices) return;              // already set from the preview
        try
        {
            var last = AppDb.Cheques().LastPrintOptions(_cheque.Id);
            if (last == null) return;
            SelectTag(CrossingCombo, last.Crossing);
            SelectTag(WordsCombo, last.WordsLanguage);
            BearerCheck.IsChecked = last.CancelBearer;
        }
        catch { /* the layout's usual choices stay */ }
    }

    private static void SelectTag(ComboBox box, string tag)
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == tag);
        if (item != null) box.SelectedItem = item;
    }

    private PrintOptions CurrentOptions() => new()
    {
        Crossing = CrossingPanel.Visibility == Visibility.Visible
            ? (CrossingCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? CrossingStyles.AcPayee
            : CrossingStyles.None,                       // no crossing field on this layout: nothing is crossed
        CancelBearer = BearerCheck.Visibility == Visibility.Visible && BearerCheck.IsChecked == true,
        WordsLanguage = WordsPanel.Visibility == Visibility.Visible
            ? (WordsCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? WordsLanguages.English
            : WordsLanguages.English
    };

    private const double Step = 0.5;

    private void ApplyShift()
    {
        _bookX = Math.Round(Math.Clamp(_bookX, -TemplateService.MaxBookShiftMm, TemplateService.MaxBookShiftMm), 1);
        _bookY = Math.Round(Math.Clamp(_bookY, -TemplateService.MaxBookShiftMm, TemplateService.MaxBookShiftMm), 1);
        _template.OffsetXMm = _baseOffsetX + _bookX;
        _template.OffsetYMm = _baseOffsetY + _bookY;
        ShiftText.Text = $"{_bookX:+0.0;-0.0;0.0} mm across, {_bookY:+0.0;-0.0;0.0} mm down";
    }

    private void Nudge(double dx, double dy) { _bookX += dx; _bookY += dy; ApplyShift(); }
    private void NudgeLeft_Click(object s, RoutedEventArgs e) => Nudge(-Step, 0);
    private void NudgeRight_Click(object s, RoutedEventArgs e) => Nudge(Step, 0);
    private void NudgeUp_Click(object s, RoutedEventArgs e) => Nudge(0, -Step);
    private void NudgeDown_Click(object s, RoutedEventArgs e) => Nudge(0, Step);
    private void NudgeReset_Click(object s, RoutedEventArgs e) { _bookX = 0; _bookY = 0; ApplyShift(); }

    // Keeps the book's alignment as soon as something has been printed with it, so a correction is not lost
    // when the cheque comes out wrong and the person answers No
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

    // Things to know before printing: text that had to be made smaller to stay on its line, or a stale date
    private void ShowWarnings()
    {
        var notes = new System.Collections.Generic.List<string>();
        try { notes.AddRange(ChequeRenderer.FitProblems(_template, _cheque, CurrentOptions())); }
        catch { /* the warning is a help only */ }

        if (DateTime.TryParse(_cheque.ChequeDate, System.Globalization.CultureInfo.InvariantCulture,
                              System.Globalization.DateTimeStyles.None, out var date) &&
            date.Date < DateTime.Today.AddDays(-180))
            notes.Add("The cheque date is more than 6 months ago, so a bank will refuse this cheque. Void it and write a new one.");

        WarningText.Text = string.Join("\n", notes.Select(n => "\u2022 " + n));
        WarningBanner.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // What went to the printer, so a good print and a bad one can be compared
    private static string Sent() => PrintHelper.LastSettings == null ? "" : "\nSent as: " + PrintHelper.LastSettings;
    private static string Recorded(string printer) => PrintHelper.LastSettings ?? printer;

    private long? TemplateId() => _template.Id == 0 ? null : _template.Id;

    private void ShowPanel(UIElement panel)
    {
        PanelStart.Visibility = panel == PanelStart ? Visibility.Visible : Visibility.Collapsed;
        PanelAsk.Visibility = panel == PanelAsk ? Visibility.Visible : Visibility.Collapsed;
        PanelNo.Visibility = panel == PanelNo ? Visibility.Visible : Visibility.Collapsed;
        ErrorBanner.Visibility = Visibility.Collapsed;
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void ExactPage_Click(object sender, RoutedEventArgs e)
    {
        var on = ExactPageCheck.IsChecked == true;
        try { new SettingsService(AppDb.Open, Session.UserName).SaveExcelPageSetup(on); }
        catch (Exception ex) { ShowError("Could not save this choice: " + ex.Message); }
    }

    private void Test_Click(object sender, RoutedEventArgs e)
    {
        if (_reprint) return;                  // hidden for reprints: a printed cheque gets no unrecorded copies
        ErrorBanner.Visibility = Visibility.Collapsed;
        try
        {
            var printer = PrintHelper.Print(ChequeRenderer.PrintPage(_template, _cheque, true, CurrentOptions()),
                                            $"Test of cheque {_cheque.NumberText}", _template);
            if (printer == null) return;                               // cancelled

            AppDb.Cheques().LogTestPrint(_cheque.Id, Recorded(printer), TemplateId());
            KeepBookShift();
            StatusText.Text = $"Test page sent to {printer}. Check it against the real cheque." +
                              (PrintHelper.LastNote == null ? "" : " " + PrintHelper.LastNote) + Sent();
            StatusText.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { ShowError("Could not print: " + ex.Message); }
    }

    private void Ruler_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        try
        {
            var printer = PrintHelper.Print(ChequeRenderer.CalibrationPage(_template), "Alignment ruler", _template);
            if (printer == null) return;                               // cancelled
            KeepBookShift();

            StatusText.Text = $"Ruler sent to {printer}. On a spoiled leaf (fed like a cheque): if the printed outline sits " +
                              "2 mm to the right of the leaf's edge, press \u25C0 four times (0.5 mm each), then print the ruler " +
                              "again to check. On plain paper: lay it over a leaf with the outline on the leaf's edges to check " +
                              "that each cross sits on its box." +
                              (PrintHelper.LastNote == null ? "" : " " + PrintHelper.LastNote) + Sent();
            StatusText.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { ShowError("Could not print: " + ex.Message); }
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        var reason = ReasonBox.Text.Trim();
        if (_reprint && reason.Length == 0)
        {
            ShowError("Please say why you are printing this cheque again.");
            ReasonBox.Focus();
            return;
        }

        try
        {
            var options = CurrentOptions();
            var printer = PrintHelper.Print(ChequeRenderer.PrintPage(_template, _cheque, false, options),
                                            $"Cheque {_cheque.NumberText}", _template);
            if (printer == null) return;                               // cancelled

            _lastPrinter = Recorded(printer);
            _printedOptions = options;
            _awaitingAnswer = true;                                    // the leaf may already be printed
            SentText.Text = Sent().Trim();
            ShowPanel(PanelAsk);
            KeepBookShift();

            // Recorded at once: whatever the answer, the leaf may now be a good cheque
            if (_reprint)
            {
                try { AppDb.Cheques().LogReprint(_cheque.Id, _lastPrinter, TemplateId(), options, reason); }
                catch (Exception ex) { ShowError("The reprint was sent but could not be recorded: " + ex.Message); }
            }
        }
        catch (Exception ex) { ShowError("Could not print: " + ex.Message); }
    }

    private void Yes_Click(object sender, RoutedEventArgs e)
    {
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

    private void No_Click(object sender, RoutedEventArgs e) => ShowPanel(PanelNo);

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        _awaitingAnswer = false;
        StatusText.Visibility = Visibility.Collapsed;
        ShowPanel(PanelStart);
    }

    private void Spoiled_Click(object sender, RoutedEventArgs e)
    {
        _awaitingAnswer = false;
        WantsVoid = true;
        DialogResult = false;
    }

    // A real cheque may already be printed: do not let the window close until the person answers
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_awaitingAnswer) return;

        e.Cancel = true;
        MessageBox.Show("You have sent this cheque to the printer. Please say whether it printed correctly " +
                        "(Yes or No) before closing, so the system matches the paper cheque.",
                        "Cheque System", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}