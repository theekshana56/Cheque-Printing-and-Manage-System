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
