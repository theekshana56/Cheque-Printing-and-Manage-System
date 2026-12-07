using System.Diagnostics;
using Cheque.Core;

namespace Cheque.Data;

// Opening an attached file: a copy is written to a private temporary folder and opened with the program the
// computer uses for it (Adobe Reader, Photos, Excel, Preview ...). Copies older than a day are removed.
public static class AttachmentFiles
{
    private static string Root => Path.Combine(Path.GetTempPath(), "ChequeSystem-files");

    public static string WriteCopy(string fileName, byte[] content)
    {
        // The type is checked when a file is attached, but it is checked again here, right before the file is
        // written out and handed to Windows to open: on a shared database the stored bytes or name could have
        // been tampered with to slip in something that would run when opened.
        if (!AttachmentRules.SafeToOpen(fileName, content))
            throw new InvalidOperationException(
                "This attachment is not a document or picture, so it was not opened. " +
                "Only PDF, pictures, Excel, Word and text files can be opened.");
        CleanUp();
        var dir = Path.Combine(Root, Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, AttachmentRules.CleanName(fileName));
        File.WriteAllBytes(path, content);
        return path;
    }

    public static void Open(string fileName, byte[] content)
    {
        var path = WriteCopy(fileName, content);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(Root)) return;
            foreach (var dir in Directory.GetDirectories(Root))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddDays(-1)) Directory.Delete(dir, true);
                }
                catch { /* still open in another program: next time */ }
            }
        }
        catch { /* tidying only */ }
    }
}
