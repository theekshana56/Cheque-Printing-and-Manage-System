using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cheque.Core;
using Microsoft.Win32;

namespace Cheque.App;

// The Admin imports a bank statement: each line with a cheque number is matched to a printed cheque of the chosen
// account (number and amount must agree) and shown before anything changes. Apply marks them cleared or returned.
public partial class StatementImportWindow : Window
{
    private List<string[]> _rows = new();
    private string _file = "";
    private bool _loading;
    private List<StatementMatch> _matches = new();

    public StatementImportWindow()
    {
        InitializeComponent();
        try
        {
            var accounts = AppDb.BankAccounts().ListAccounts(false);
            AccountCombo.ItemsSource = accounts.Select(a => new ComboItem(a.Id, $"{a.BankName}  {a.NumberMasked}  ({a.AccountName})")).ToList();
            AccountCombo.DisplayMemberPath = nameof(ComboItem.Text);
            if (accounts.Count > 0) AccountCombo.SelectedIndex = 0;
        }
        catch (Exception ex) { ShowError("Could not read the bank accounts: " + ex.Message); }
        SummaryText.Text = "Choose the statement file.";
    }

    private record ComboItem(long Id, string Text);

    private void ShowError(string message)
    {
        ErrorMessage.Text = "\u26A0  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choose the bank statement",
            Filter = "Bank statement (*.xlsx;*.csv)|*.xlsx;*.csv|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;
        ErrorBanner.Visibility = Visibility.Collapsed;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            _rows = TableReader.Read(dlg.FileName);
            _file = dlg.FileName;
            FileBox.Text = Path.GetFileName(dlg.FileName);
            if (_rows.Count == 0) throw new InvalidOperationException("The file is empty.");
            FillMapping(StatementReader.Guess(_rows));
            MappingPanel.IsEnabled = true;
            Rematch();
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { Mouse.OverrideCursor = null; }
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
            combo.DisplayMemberPath = nameof(ComboItem.Text);
            combo.SelectedItem = choices.First(c => c.Id == col);
        }
        _headerRow = m.HeaderRow;
        _loading = false;
    }

    private int _headerRow = -1;

    private static int Col(ComboBox box) => box.SelectedItem is ComboItem c ? (int)c.Id : -1;

    private void Mapping_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && _rows.Count > 0) Rematch();
    }

    private void Account_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_rows.Count > 0) Rematch();
    }

    private void Rematch()
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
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
            _matches = AppDb.Cheques().MatchStatement(account.Id, lines)
                .OrderByDescending(x => x.CanApply).ThenBy(x => x.Line.ChequeNumber == null).ThenBy(x => x.Line.RowNumber).ToList();
            LinesGrid.ItemsSource = _matches;
            UpdateSummary();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void Include_Click(object sender, RoutedEventArgs e) => UpdateSummary();

    private void UpdateSummary()
    {
        var clear = _matches.Count(x => x.Include && x.Action == "CLEAR");
        var ret = _matches.Count(x => x.Include && x.Action == "RETURN");
        var cheques = _matches.Count(x => x.Line.ChequeNumber != null);
        var problems = _matches.Count(x => x.Line.ChequeNumber != null && !x.CanApply);
        SummaryText.Text = $"{_matches.Count} lines read  \u00B7  {cheques} with a cheque number  \u00B7  " +
                           $"{clear} to mark cleared  \u00B7  {ret} to mark returned" +
                           (problems > 0 ? $"  \u00B7  {problems} cheque lines need a look (see \u201cWhat will happen\u201d)" : "");
        ApplyButton.IsEnabled = clear + ret > 0;
        ApplyButton.Content = clear + ret > 0 ? $"Apply ({clear + ret})" : "Apply";
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        var chosen = _matches.Where(x => x.Include && x.CanApply).ToList();
        if (chosen.Count == 0) return;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            var (cleared, returned) = AppDb.Cheques().ApplyStatement(chosen, _file);
            Mouse.OverrideCursor = null;
            MessageBox.Show(this, $"{cleared} cheque{(cleared == 1 ? "" : "s")} marked cleared and {returned} marked returned.",
                            "Import bank statement", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Mouse.OverrideCursor = null;
            ShowError(ex.Message);
            Rematch();
        }
    }
}
