using System.Text.Json;

namespace Cheque.Mac;

// How this Mac prints the cheques of one bank account: the printer, the paper, and this Mac's own small
// alignment correction. Kept on this Mac only (another computer has another printer).
public class PrintSettings
{
    public string? Printer { get; set; }
    public bool ExactPage { get; set; } = true;     // a page exactly the cheque's size (one leaf fed by hand)
    public double ShiftXMm { get; set; }            // this Mac's correction, added to the layout's printer shift
    public double ShiftYMm { get; set; }
    public string? GoodSettings { get; set; }       // how the last cheque that came out right was sent

    public const double MaxShiftMm = 20;

    private static string FileFor(long accountId) => MacPaths.NoteFile($"print-account-{accountId}.json");

    public static PrintSettings Load(long accountId)
    {
        try
        {
            var file = FileFor(accountId);
            if (File.Exists(file)) return JsonSerializer.Deserialize<PrintSettings>(File.ReadAllText(file)) ?? new PrintSettings();
        }
        catch { /* start again from the usual settings */ }
        return new PrintSettings();
    }

    public void Save(long accountId)
    {
        try { File.WriteAllText(FileFor(accountId), JsonSerializer.Serialize(this)); }
        catch { /* only a convenience */ }
    }
}
