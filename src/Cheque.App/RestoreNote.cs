using System.IO;
using Cheque.Data;

namespace Cheque.App;

public static class RestoreNote
{
    private static string NoteFile => AppPaths.NoteFile("restore_note.txt");      // per company

    public static void Write(string text) => File.WriteAllText(NoteFile, text);

    /// <summary>Called after a successful sign-in: records a pending restore in the activity log.</summary>
    public static void ApplyAfterLogin(string userName)
    {
        if (!File.Exists(NoteFile)) return;
        var text = File.ReadAllText(NoteFile);
        DatabaseSetup.Audit(AppPaths.DbFile, Session.KeyHex, userName, "BACKUP_RESTORED", text);
        File.Delete(NoteFile);
    }
}