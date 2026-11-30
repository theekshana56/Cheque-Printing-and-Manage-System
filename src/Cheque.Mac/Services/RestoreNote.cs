using Cheque.Data;

namespace Cheque.Mac;

// A backup restored before anyone signed in is written to the activity log at the next sign-in
public static class RestoreNote
{
    private static string NoteFile => MacPaths.NoteFile("restore_note.txt");

    public static void Write(string text) => File.WriteAllText(NoteFile, text);

    public static void ApplyAfterLogin(string userName)
    {
        if (!File.Exists(NoteFile)) return;
        DatabaseSetup.Audit(MacPaths.DbFile, Session.KeyHex, userName, "BACKUP_RESTORED", File.ReadAllText(NoteFile));
        File.Delete(NoteFile);
    }
}
