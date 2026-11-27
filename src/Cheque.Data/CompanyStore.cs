using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cheque.Data;

// One company: its own folder with its own database, its own users and passwords, and its own backups.
// Like a QuickBooks company file. Id = the folder name (never changes); Name = what people see.
public record CompanyInfo(string Id, string Name, string Folder)
{
    public string DbFile => Path.Combine(Folder, "cheque.db");
    public string KeyFile => Path.Combine(Folder, "cheque.keys");
    public string BackupFolder => Path.Combine(Folder, "backups");
}

// The companies kept on this PC, in C:\ProgramData\ChequeSystem\Companies\<id>\
public static class CompanyStore
{
    public const string RootName = "Companies";
    private const string InfoName = "company.json";
    private static readonly Regex IdRule = new("^[a-z0-9][a-z0-9-]{0,40}$");

    public static string Root(string dataDir) => Path.Combine(dataDir, RootName);

    public static bool IsValidId(string? id) => id != null && IdRule.IsMatch(id);

    public static List<CompanyInfo> List(string dataDir)
    {
        var root = Root(dataDir);
        if (!Directory.Exists(root)) return new List<CompanyInfo>();
        return Directory.GetDirectories(root)
            .Select(d => Load(dataDir, Path.GetFileName(d)))
            .Where(c => c != null && (File.Exists(c.KeyFile) || File.Exists(c.DbFile)))
            .Select(c => c!)
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static CompanyInfo? Find(string dataDir, string? id) => IsValidId(id) ? Load(dataDir, id!) : null;

    private static CompanyInfo? Load(string dataDir, string id)
    {
        if (!IsValidId(id)) return null;
        var folder = Path.Combine(Root(dataDir), id);
        if (!Directory.Exists(folder)) return null;
        return new CompanyInfo(id, ReadName(folder) ?? id, folder);
    }

    // A new, empty company folder. The setup then creates its database and its Admin.
    public static CompanyInfo Create(string dataDir, string name)
    {
        var baseId = Slug(name);
        var id = baseId;
        for (var n = 2; Directory.Exists(Path.Combine(Root(dataDir), id)); n++) id = $"{baseId}-{n}";

        var folder = Path.Combine(Root(dataDir), id);
        Directory.CreateDirectory(folder);
        SetName(folder, name);
        return new CompanyInfo(id, name.Trim(), folder);
    }

    // Removes a company folder that never got its data (setup cancelled). Never removes one with data.
    public static void DeleteIfEmpty(CompanyInfo c)
    {
        try
        {
            if (File.Exists(c.DbFile) || File.Exists(c.KeyFile)) return;
            if (Directory.GetFiles(c.Folder).All(f => Path.GetFileName(f) == InfoName) && Directory.GetDirectories(c.Folder).Length == 0)
                Directory.Delete(c.Folder, true);
        }
        catch { /* an empty folder left behind does no harm */ }
    }

    // The name people see. Kept in a small file so it can be shown before anyone signs in.
    public static void SetName(string folder, string name)
    {
        var clean = (name ?? "").Trim();
        if (clean.Length == 0) return;
        if (clean.Length > 80) clean = clean[..80];
        try { File.WriteAllText(Path.Combine(folder, InfoName), JsonSerializer.Serialize(new { name = clean })); }
        catch { /* the folder name is shown instead */ }
    }

    private static string? ReadName(string folder)
    {
        try
        {
            var file = Path.Combine(folder, InfoName);
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() : null;
        }
        catch { return null; }
    }

    private static string Slug(string name)
    {
        var s = Regex.Replace((name ?? "").Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (s.Length > 30) s = s[..30].Trim('-');
        return s.Length == 0 ? "company" : s;
    }

    // ---------- from one company per PC (versions before 1.4) ----------

    // The files of the old layout, directly in the data folder. They move into Companies\main\.
    private static readonly string[] LegacyFiles =
        { "cheque.db", "cheque.db-wal", "cheque.db-shm", "cheque.keys", "failed_logins.txt", "restore_note.txt", "last_user.txt" };

    public static bool HasLegacyData(string dataDir)
        => File.Exists(Path.Combine(dataDir, "cheque.db")) || File.Exists(Path.Combine(dataDir, "cheque.keys"));

    // Moves the one company of an older version into the Companies folder. Safe to call every start:
    // it does something only once. Both the program and the server call it, so they take turns.
    public static string? MigrateLegacy(string dataDir)
    {
        if (!HasLegacyData(dataDir)) return null;

        Mutex? gate = null;
        var mine = false;
        try
        {
            try
            {
                gate = new Mutex(false, @"Global\ChequeSystem-CompanyMove");
                mine = gate.WaitOne(TimeSpan.FromSeconds(30));
            }
            catch (AbandonedMutexException) { mine = true; }
            catch { /* made by the server under another account: carry on, the checks below still hold */ }

            if (!HasLegacyData(dataDir)) return null;       // the other one already did it

            var id = "main";
            for (var n = 2; Directory.Exists(Path.Combine(Root(dataDir), id)); n++) id = $"main-{n}";
            var folder = Path.Combine(Root(dataDir), id);
            Directory.CreateDirectory(folder);

            // All or nothing: if a file is in use, everything moved so far goes back and the old layout stays
            var moved = new List<(string From, string To)>();
            try
            {
                var names = LegacyFiles
                    .Concat(Directory.GetFiles(dataDir, "cheque.db.*").Select(Path.GetFileName))
                    .Concat(Directory.GetFiles(dataDir, "cheque.keys.*").Select(Path.GetFileName))
                    .Distinct()
                    .ToList();
                foreach (var name in names)
                {
                    var from = Path.Combine(dataDir, name!);
                    if (!File.Exists(from)) continue;
                    var to = Path.Combine(folder, name!);
                    File.Move(from, to);
                    moved.Add((from, to));
                }
            }
            catch
            {
                foreach (var (from, to) in Enumerable.Reverse(moved))
                    try { File.Move(to, from); } catch { }
                try { Directory.Delete(folder, true); } catch { }
                throw;
            }

            var backups = Path.Combine(dataDir, "backups");
            if (Directory.Exists(backups))
                try { Directory.Move(backups, Path.Combine(folder, "backups")); } catch { /* old backups stay where they are */ }

            SetName(folder, "My company");      // the real name is written at the next sign-in
            return id;
        }
        finally
        {
            if (mine) try { gate!.ReleaseMutex(); } catch { }
            gate?.Dispose();
        }
    }
}
