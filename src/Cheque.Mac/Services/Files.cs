using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac;

// Choosing files to open or save, opening a finished file, and exporting a list to Excel or CSV
public static class Files
{
    public static readonly FilePickerFileType Excel = new("Excel workbook") { Patterns = new[] { "*.xlsx" } };
    public static readonly FilePickerFileType Csv = new("CSV file") { Patterns = new[] { "*.csv" } };

    public static async Task<string?> PickOpen(Window owner, string title, params FilePickerFileType[] types)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = types.Length > 0 ? types : null
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public static async Task<string?> PickSave(Window owner, string title, string suggestedName, string defaultExtension,
                                               params FilePickerFileType[] types)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = defaultExtension,
            FileTypeChoices = types.Length > 0 ? types : null,
            ShowOverwritePrompt = true
        });
        return file?.TryGetLocalPath();
    }

    // Opens a file with the program the Mac uses for it (Numbers or Excel, Preview ...)
    public static void OpenWithDefaultApp(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { /* the file is saved; opening it is only a convenience */ }
    }

    // Asks where to save, saves (Excel or CSV, from the chosen name), writes one line in the activity log, opens it
    public static async Task Export(Window owner, string baseName, string what, Func<ExportTable> build)
    {
        try
        {
            var path = await PickSave(owner, "Export", $"{baseName}-{DateTime.Today:yyyy-MM-dd}.xlsx", "xlsx", Excel, Csv);
            if (path == null) return;
            var table = build();
            TableExport.Save(path, table);
            try
            {
                using var c = Db.Open();
                new AuditWriter(c).Write(Session.UserName, "REPORT_EXPORTED",
                                         $"{what} ({table.Rows.Count} rows, {Path.GetExtension(path)})");
            }
            catch { /* the file is already saved */ }
            OpenWithDefaultApp(path);
        }
        catch (Exception ex) { await Dialogs.Warn(owner, "Could not export: " + ex.Message); }
    }
}
