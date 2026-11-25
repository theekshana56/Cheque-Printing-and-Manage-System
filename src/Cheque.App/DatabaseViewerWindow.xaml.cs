using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class DatabaseViewerWindow : Window
{
    private ExportTable? _current;
    private readonly DatabaseViewerService _service = new(AppDb.Open);

    public DatabaseViewerWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            try
            {
                foreach (var (name, rows) in _service.Tables())
                    TableBox.Items.Add(new ComboBoxItem { Content = $"{name}  ({rows})", Tag = name });
                if (TableBox.Items.Count > 0) TableBox.SelectedIndex = 0;
            }
            catch (Exception ex) { InfoText.Text = "Could not read the database: " + ex.Message; }
        };
    }

    private void Table_Changed(object sender, SelectionChangedEventArgs e) => Reload();
    private void Filter_Changed(object sender, TextChangedEventArgs e) { if (IsLoaded) Reload(); }

    private void Reload()
    {
        if ((TableBox.SelectedItem as ComboBoxItem)?.Tag is not string table) return;
        try
        {
            _current = _service.Read(table, FilterBox.Text);

            var dt = new DataTable();
            foreach (var h in _current.Headers) dt.Columns.Add(h, typeof(string));
            foreach (var r in _current.Rows)
                dt.Rows.Add(r.Select(c => c == null ? "" : Convert.ToString(c, System.Globalization.CultureInfo.InvariantCulture)).Cast<object>().ToArray());
            Grid.ItemsSource = dt.DefaultView;

            InfoText.Text = $"{_current.Rows.Count} row(s) shown from \u201C{table}\u201D" +
                            (_current.Rows.Count >= DatabaseViewerService.MaxRows ? " (limited to the newest 2000)." : ".");
        }
        catch (Exception ex) { InfoText.Text = "Could not read this table: " + ex.Message; }
    }

    // Column titles with an underscore would lose it in the grid header: show them as they are
    private void Grid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
        => e.Column.Header = e.PropertyName;

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var t = _current;
        ExportHelper.Run("Table-" + t.Title, "Database table " + t.Title, () => t);
    }
}