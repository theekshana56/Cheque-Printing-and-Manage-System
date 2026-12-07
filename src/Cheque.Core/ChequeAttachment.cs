using System.Globalization;

namespace Cheque.Core;

// A file kept with a cheque: the scanned invoice, a quotation, a bill. Content is only loaded when it is opened,
// except for a file that was just chosen and is waiting to be saved with the cheque (Id 0).
public class ChequeAttachment
{
    public long Id { get; set; }
    public long ChequeId { get; set; }
    public string FileName { get; set; } = "";
    public long SizeBytes { get; set; }
    public string AddedBy { get; set; } = "";
    public string AddedAt { get; set; } = "";
    public byte[]? Content { get; set; }

    public bool IsNew => Id == 0;
    public string SizeText => AttachmentRules.SizeText(SizeBytes);
    public string KindText => AttachmentRules.KindOf(FileName);
    public string AddedText => IsNew
        ? "Added when you save"
        : $"Added by {AddedBy}" + (DateTime.TryParse(AddedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
              ? $" on {at.ToLocalTime():d MMM yyyy}" : "");
    public string DetailText => $"{KindText}  ·  {SizeText}  ·  {AddedText}";
}

public static class AttachmentRules
{
    public const long MaxBytes = 8L * 1024 * 1024;     // a phone photo or a scanned PDF fits easily
    public const int MaxPerCheque = 20;
    public const int MaxInvoiceLength = 60;
    public const int MaxMemoLength = 300;

    // Documents and pictures only: nothing that can run as a program when it is opened
    public static readonly string[] Extensions =
        { ".pdf", ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".heic", ".webp",
          ".xlsx", ".xls", ".csv", ".docx", ".doc", ".txt" };

    // For the Windows file dialog
    public static string DialogFilter =>
        "Invoices and documents|" + string.Join(";", Extensions.Select(e => "*" + e)) +
        "|PDF (*.pdf)|*.pdf|Pictures|*.jpg;*.jpeg;*.png;*.heic;*.webp;*.gif;*.bmp;*.tif;*.tiff";

    public static string KindOf(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => "PDF",
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".tif" or ".tiff" or ".heic" or ".webp" => "Picture",
        ".xlsx" or ".xls" or ".csv" => "Spreadsheet",
        ".docx" or ".doc" => "Document",
        ".txt" => "Text",
        _ => "File"
    };

    public static string SizeText(long bytes)
        => bytes >= 1024 * 1024 ? (bytes / 1024d / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " MB"
         : bytes >= 1024 ? Math.Max(1, bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KB"
         : bytes + " bytes";

    // The name kept with the file: no folder, nothing a file system would refuse
    public static string CleanName(string fileName)
    {
        var name = Path.GetFileName((fileName ?? "").Replace('\\', '/').Split('/').Last()).Trim();
        foreach (var c in Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '|', '?', '*' }))
            name = name.Replace(c, '_');
        if (name.Length > 120)
        {
            var ext = Path.GetExtension(name);
            name = name[..(120 - ext.Length)] + ext;
        }
        return name.Length == 0 ? "file" : name;
    }

    // Why this file cannot be attached, or null
    public static string? Problem(string fileName, byte[] content)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (!Extensions.Contains(ext))
            return $"\"{fileName}\" cannot be attached. Attach a PDF, a picture (JPG, PNG), or an Excel, Word or text file.";
        if (content.Length == 0) return $"\"{fileName}\" is empty.";
        if (content.Length > MaxBytes)
            return $"\"{fileName}\" is {SizeText(content.Length)}. A file can be at most {SizeText(MaxBytes)}: " +
                   "scan it at a lower resolution, or save the picture smaller.";
        // A program renamed to look like a document is refused (Windows programs start with "MZ")
        if (content.Length >= 2 && content[0] == (byte)'M' && content[1] == (byte)'Z')
            return $"\"{fileName}\" is a program, not a document, so it cannot be attached.";
        return null;
    }

    // Checked again right before a saved file is written out and opened, in case the stored bytes or the
    // stored name are not what was attached (for example a tampered shared database). Same rules as attaching:
    // only a known document or picture type, and never a Windows program ("MZ").
    public static bool SafeToOpen(string fileName, byte[] content)
        => Extensions.Contains(Path.GetExtension(fileName).ToLowerInvariant())
           && !(content.Length >= 2 && content[0] == (byte)'M' && content[1] == (byte)'Z');

    // Cleans what was typed: trimmed, and empty becomes nothing
    public static string? CleanText(string? text, int max)
    {
        var t = (text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (t.Length == 0) return null;
        return t.Length > max ? t[..max] : t;
    }
}
