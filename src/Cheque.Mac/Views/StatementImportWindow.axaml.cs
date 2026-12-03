using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Controls;
using Avalonia.Media;
using Cheque.Core;

namespace Cheque.Mac.Views;

// The Admin imports a bank statement (the same as on Windows): each line with a cheque number is matched to a printed
// cheque of the chosen account (number and amount must agree) and shown before anything changes.
// Apply marks them cleared or returned.
public partial class StatementImportWindow : Window
{
    private List<string[]> _rows = new();
    private string _file = "";
    private bool _loading;
    private int _headerRow = -1;
    private List<StatementMatch> _matches = new();

    public bool Applied { get; private set; }

    // "What will happen" in blue when it clears, red when it is returned, grey when nothing happens
    public static readonly IValueConverter ActionBrush = new FuncValueConverter<string?, IBrush>(a => Brush.Parse(
        a == "CLEAR" ? "#175CD3" : a == "RETURN" ? "#B42318" : "#667085"));
    public static readonly IValueConverter ActionWeight = new FuncValueConverter<string?, FontWeight>(a =>
        string.IsNullOrEmpty(a) ? FontWeight.Normal : FontWeight.SemiBold);

    public StatementImportWindow()
    {
        InitializeComponent();
        try
        {
            var accounts = Db.BankAccounts().ListAccounts(false);
            AccountCombo.ItemsSource = accounts.Select(a => new ComboItem(a.Id, $"{a.BankName}  {a.NumberMasked}  ({a.AccountName})")).ToList();
            if (accounts.Count > 0) AccountCombo.SelectedIndex = 0;
        }
        catch (Exception ex) { ShowError("Could not read the bank accounts: " + ex.Message); }
        SummaryText.Text = "Choose the statement file.";
    }

    public record ComboItem(long Id, string Text)
    {
        public override string ToString() => Text;
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private async void Choose_Click(object? sender, RoutedEventArgs e)
    {
        var path = await Files.PickOpen(this, "Choose the bank statement", Files.Excel, Files.Csv);
        if (path == null) return;
        ErrorBanner.IsVisible = false;
        try
        {
            _rows = await Task.Run(() => TableReader.Read(path));
            _file = path;
            FileBox.Text = Path.GetFileName(path);
            if (_rows.Count == 0) throw new InvalidOperationException("The file is empty.");
            FillMapping(StatementReader.Guess(_rows));
            MappingPanel.IsEnabled = true;
            Rematch();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    // The column choices: the headings of the file (or "Column 1, 2 ..."), and "(none)"
    private void FillMapping(StatementMapping m)
    {
        _loading = true;
        var width = _rows.Max(r => r.Length);
        var heads = m.HeaderRow >= 0 ? _rows[m.HeaderRow] : Array.Empty<string>();
        var choices = new List<ComboItem> { new(-1, "(none)") };
        for (var i = 0; i < width; i++)
        {
            var h = i < heads.Length ? (heads[i] ?? "").Trim() : "";
            choices.Add(new ComboItem(i, h.Length > 0 ? h : $"Column {i + 1}"));
        }
        foreach (var (combo, col) in new[] { (DateCombo, m.DateCol), (ChequeCombo, m.ChequeCol), (DescCombo, m.DescCol),
                                             (DebitCombo, m.DebitCol), (CreditCombo, m.CreditCol) })
        {
            combo.ItemsSource = choices;
            combo.SelectedItem = choices.First(c => c.Id == col);
        }
        _headerRow = m.HeaderRow;
        _loading = false;
    }

    private static int Col(ComboBox box) => box.SelectedItem is ComboItem c ? (int)c.Id : -1;

    private void Mapping_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_loading && _rows.Count > 0) Rematch();
    }

    private void Account_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_rows.Count > 0) Rematch();
    }

    private void Rematch()
    {
        ErrorBanner.IsVisible = false;
        if (AccountCombo.SelectedItem is not ComboItem account) { ShowError("Choose the bank account of this statement."); return; }
        var m = new StatementMapping
        {
            HeaderRow = _headerRow,
            DateCol = Col(DateCombo), ChequeCol = Col(ChequeCombo), DescCol = Col(DescCombo),
            DebitCol = Col(DebitCombo), CreditCol = Col(CreditCombo)
        };
        if (m.DateCol < 0 || (m.DebitCol < 0 && m.CreditCol < 0))
        {
            LinesGrid.ItemsSource = null;
            ApplyButton.IsEnabled = false;
            SummaryText.Text = "Choose at least the date column and the debit (withdrawal) column.";
            return;
        }
        try
        {
            var lines = StatementReader.Lines(_rows, m);
            _matches = Db.Cheques().MatchStatement(account.Id, lines)
                .OrderByDescending(x => x.CanApply).ThenBy(x => x.Line.ChequeNumber == null).ThenBy(x => x.Line.RowNumber).ToList();
            LinesGrid.ItemsSource = _matches;
            UpdateSummary();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void Include_Click(object? sender, RoutedEventArgs e)
    {
        // The tick is written to the line straight away, then the totals are counted again
        if (sender is CheckBox { DataContext: StatementMatch m } box) m.Include = box.IsChecked == true;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var clear = _matches.Count(x => x.Include && x.Action == "CLEAR");
        var ret = _matches.Count(x => x.Include && x.Action == "RETURN");
        var cheques = _matches.Count(x => x.Line.ChequeNumber != null);
        var problems = _matches.Count(x => x.Line.ChequeNumber != null && !x.CanApply);
        SummaryText.Text = $"{_matches.Count} lines read  ·  {cheques} with a cheque number  ·  " +
                           $"{clear} to mark cleared  ·  {ret} to mark returned" +
                           (problems > 0 ? $"  ·  {problems} cheque lines need a look (see \"What will happen\")" : "");
        ApplyButton.IsEnabled = clear + ret > 0;
        ApplyButton.Content = clear + ret > 0 ? $"Apply ({clear + ret})" : "Apply";
    }

    private async void Apply_Click(object? sender, RoutedEventArgs e)
    {
        var chosen = _matches.Where(x => x.Include && x.CanApply).ToList();
        if (chosen.Count == 0) return;
        try
        {
            ApplyButton.IsEnabled = false;
            var (cleared, returned) = await Task.Run(() => Db.Cheques().ApplyStatement(chosen, _file));
            await Dialogs.Info(this, $"{cleared} cheque{(cleared == 1 ? "" : "s")} marked cleared and {returned} marked returned.",
                               "Import bank statement");
            Applied = true;
            Close();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            Rematch();
        }
    }
}
