using System.Security.Cryptography;
using System.Text.Json;

namespace Cheque.Data;

// One person may be signed in to a company on only one computer at a time.
// Each sign-in keeps a small file in a folder next to the company file ("C-Range.chq.signins") and refreshes it every
// minute while it is in use. A file not refreshed for 3 minutes belongs to a computer that was switched off or lost its
// connection: it no longer counts. The program (a sign-in on the main PC itself) and the Cheque System Server (sign-ins
// from the other PCs) both write and read these files. Like the database, they cannot be read over the network.
public static class SignInPresence
{
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(3);
    public const string OnThisPc = "local";          // signed in on the main PC itself
    public const string OverNetwork = "network";     // signed in from another PC, through the server

    public sealed record Entry(string Id, string User, string DisplayName, string Pc, string Where, DateTime StartedUtc);

    public static string FolderOf(CompanyInfo c) => c.File + ".signins";
    private static string FileOf(CompanyInfo c, string id) => Path.Combine(FolderOf(c), id + ".json");

    // Not secret (the server's sign-in tickets are never written to disk)
    public static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

    public static void Write(CompanyInfo c, Entry e)
    {
        Directory.CreateDirectory(FolderOf(c));
        File.WriteAllText(FileOf(c, e.Id), JsonSerializer.Serialize(e));
    }

    // Still in use. If the file has gone (tidied away), it is written again.
    public static void Touch(CompanyInfo c, Entry e)
    {
        var f = FileOf(c, e.Id);
        if (File.Exists(f)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow);
        else Write(c, e);
    }

    public static void Remove(CompanyInfo c, string id)
    {
        try { File.Delete(FileOf(c, id)); } catch { /* gone already, or tidied later */ }
    }

    // Removes every entry of one kind (the server when it starts: its sign-ins from before are gone)
    public static void RemoveAll(CompanyInfo c, string where)
    {
        foreach (var e in All(c).Where(e => e.Where == where)) Remove(c, e.Id);
    }

    // This person's sign-ins that are still in use, apart from the one given
    public static List<Entry> Active(CompanyInfo c, string user, string? exceptId = null)
        => All(c).Where(e => e.User == user && e.Id != exceptId).ToList();

    private static List<Entry> All(CompanyInfo c)
    {
        var list = new List<Entry>();
        var dir = FolderOf(c);
        if (!Directory.Exists(dir)) return list;
        foreach (var f in Directory.EnumerateFiles(dir, "*.json"))
        {
            try
            {
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > Fresh)
                {
                    try { File.Delete(f); } catch { }
                    continue;
                }
                if (JsonSerializer.Deserialize<Entry>(File.ReadAllText(f)) is { } e && e.Id == Path.GetFileNameWithoutExtension(f))
                    list.Add(e);
            }
            catch { /* a file being written or removed at this moment */ }
        }
        return list;
    }

    // What the second computer is told
    public static string AlreadyText(Entry e) => AlreadyText(e.DisplayName, e.Pc, e.StartedUtc);

    public static string AlreadyText(string displayName, string pc, DateTime startedUtc)
        => $"{displayName} is already signed in on another computer ({pc}, since {startedUtc.ToLocalTime():HH:mm}).\n\n" +
           "The same person cannot be signed in on two computers at once. Sign out on that computer first. " +
           "If it was switched off or lost its connection, you can sign in here after 3 minutes.";
}

// A sign-in on this computer itself (not through a server): announced while it lasts, refreshed every minute
public static class LocalSignIn
{
    private static readonly object Gate = new();
    private static Timer? _timer;
    private static CompanyInfo? _company;
    private static SignInPresence.Entry? _entry;

    // Null when this person is not signed in anywhere else; otherwise the message to show.
    // A sign-in left over on this same computer (the program was closed without signing out) does not count.
    public static string? Problem(CompanyInfo company, string user)
    {
        try
        {
            foreach (var e in SignInPresence.Active(company, user))
            {
                if (e.Where == SignInPresence.OnThisPc && e.Pc == Environment.MachineName)
                {
                    SignInPresence.Remove(company, e.Id);
                    continue;
                }
                return SignInPresence.AlreadyText(e);
            }
        }
        catch { /* the folder could not be read: the check must not stop work on this computer */ }
        return null;
    }

    public static void Begin(CompanyInfo company, string user, string displayName)
    {
        lock (Gate)
        {
            EndLocked();
            _company = company;
            _entry = new SignInPresence.Entry(SignInPresence.NewId(), user, displayName, Environment.MachineName,
                                              SignInPresence.OnThisPc, DateTime.UtcNow);
            try { SignInPresence.Write(company, _entry); } catch { /* tried again every minute */ }
            _timer = new Timer(_ =>
            {
                lock (Gate)
                {
                    if (_company == null || _entry == null) return;
                    try { SignInPresence.Touch(_company, _entry); } catch { }
                }
            }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        }
    }

    public static void End()
    {
        lock (Gate) EndLocked();
    }

    private static void EndLocked()
    {
        _timer?.Dispose();
        _timer = null;
        if (_company != null && _entry != null) SignInPresence.Remove(_company, _entry.Id);
        _company = null;
        _entry = null;
    }
}
