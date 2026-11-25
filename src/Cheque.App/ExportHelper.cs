using System;
using System.Diagnostics;
using System.Windows;
using Cheque.Core;
using Cheque.Data;
using Microsoft.Win32;

namespace Cheque.App;

public static class ExportHelper
{
    // Asks where to save; the chosen file type (Excel or CSV) decides the format
    public static string? Ask(string baseName)
    {
        var dlg = new SaveFileDialog
        {
            FileName = baseName,
            Filter = "Excel workbook (*.xlsx)|*.xlsx|CSV file (*.csv)|*.csv",
            DefaultExt = ".xlsx",
            AddExtension = true
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    // Saves, writes one line in the activity log, and opens the file
    public static void Save(string path, ExportTable table, string what)
    {
        TableExport.Save(path, table);
        try
        {
            using var c = AppDb.Open();
            new AuditWriter(c).Write(Session.UserName, "REPORT_EXPORTED", $"{what} ({table.Rows.Count} rows, {System.IO.Path.GetExtension(path)})");
        }
        catch { /* the file is already saved */ }
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public static void Run(string baseName, string what, Func<ExportTable> build)
    {
        try
        {
            var path = Ask($"{baseName}-{DateTime.Today:yyyy-MM-dd}");
            if (path == null) return;
            Save(path, build(), what);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not export: " + ex.Message, "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
