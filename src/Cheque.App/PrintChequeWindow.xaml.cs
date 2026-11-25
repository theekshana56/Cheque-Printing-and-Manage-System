using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;

namespace Cheque.App;

public partial class PrintChequeWindow : Window
{
    private readonly ChequeRow _cheque;
    private readonly ChequeTemplate _template;
    private string? _lastPrinter;
    private PrintOptions? _printedOptions;    // the crossing choices that went to the printer
    private bool _awaitingAnswer;     // a real print was sent and the person has not said how it went

    // True when the person says the leaf is spoiled, so the Cheques page should open the void window
    public bool WantsVoid { get; private set; }

    public PrintChequeWindow(ChequeRow cheque)
    {
        InitializeComponent();
        _cheque = cheque;
        _template = AppDb.Templates().Get(cheque.BankAccountId);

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

        if (_template.Id == 0)
        {
            NoLayoutBanner.Visibility = Visibility.Visible;
            PrintButton.IsEnabled = false;
        }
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

    private void Test_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        try
        {
            var printer = PrintHelper.Print(ChequeRenderer.PrintPage(_template, _cheque, true, CurrentOptions()),
                                            $"Test of cheque {_cheque.NumberText}", _template);
            if (printer == null) return;                               // cancelled

            AppDb.Cheques().LogTestPrint(_cheque.Id, printer, TemplateId());
            StatusText.Text = $"Test page sent to {printer}. Check it against the real cheque.";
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

            StatusText.Text = $"Ruler sent to {printer}. Hold it against the light over a real leaf. If a cross sits " +
                              "2 mm to the right of the printed box, press \u25C0 four times (0.5 mm each).";
            StatusText.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { ShowError("Could not print: " + ex.Message); }
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        try
        {
            var options = CurrentOptions();
            var printer = PrintHelper.Print(ChequeRenderer.PrintPage(_template, _cheque, false, options),
                                            $"Cheque {_cheque.NumberText}", _template);
            if (printer == null) return;                               // cancelled

            _lastPrinter = printer;
            _printedOptions = options;
            _awaitingAnswer = true;
            ShowPanel(PanelAsk);
        }
        catch (Exception ex) { ShowError("Could not print: " + ex.Message); }
    }

    private void Yes_Click(object sender, RoutedEventArgs e)
    {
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