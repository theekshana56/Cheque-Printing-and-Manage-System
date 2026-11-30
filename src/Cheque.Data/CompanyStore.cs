using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Cheque.Data;

// One company = one company file, like a QuickBooks .QBW file. "C-Range.chq" is the (encrypted) database.
// Next to it, like QuickBooks' .TLG and .ND files:
//   C-Range.chq.keys     the company's users and passwords
//   C-Range.chq.nd       written by the main PC when the company is shared: where its server is
//   C-Range backups\     the company's backups
public record CompanyInfo(string Id, string Name, string File)
{
    public string DbFile => File;
    public string KeyFile => File + ".keys";
    public string NdFile => File + ".nd";
    public string Folder => Path.GetDirectoryName(File) ?? "";
    public string BackupFolder => Path.Combine(Folder, Path.GetFileNameWithoutExtension(File) + " backups");
}

public static class CompanyFiles
{
    public const string Extension = ".chq";

    // Where new company files go unless the person chooses another place.
    // Windows: C:\Cheque System\Company Files. Not under Documents: Windows Security's "Controlled folder access"
    // can block programs from writing there.
    // Mac: ~/Cheque System/Company Files. Not under Documents or Desktop: those are often kept in iCloud, and a
    // database that iCloud copies while it is open can be damaged.
    public static string DefaultFolder => OperatingSystem.IsWindows()
        ? Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\", "Cheque System", "Company Files")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Cheque System", "Company Files");

    public static CompanyInfo FromFile(string path, string? id = null)
    {
        var full = Path.GetFullPath(WithExtension(path));
        return new CompanyInfo(id ?? LocalId(full), Path.GetFileNameWithoutExtension(full), full);
    }

    // A stable id for a company file on this PC (from its location)
    public static string LocalId(string fullPath)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant())))[..16].ToLowerInvariant();

    public static bool Exists(CompanyInfo c) => File.Exists(c.DbFile) || File.Exists(c.KeyFile);

    public static string WithExtension(string path)
        => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? path : path + Extension;

    // On another PC (\\SERVER\share\... or a mapped network drive; on a Mac a shared folder under /Volumes)
    public static bool IsNetworkPath(string path)
    {
        if (path.StartsWith(@"\\")) return true;
        try
        {
            var full = Path.GetFullPath(path);
            if (OperatingSystem.IsWindows())
            {
                var root = Path.GetPathRoot(full);
                return !string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Network;
            }

            // Mac and Linux: every folder is under "/", so find the mounted drive the file is really on
            var drive = DriveInfo.GetDrives()
                .Where(d => full.StartsWith(d.RootDirectory.FullName.TrimEnd('/') + "/", StringComparison.Ordinal))
                .OrderByDescending(d => d.RootDirectory.FullName.Length)
                .FirstOrDefault();
            if (drive == null) return false;
            if (drive.DriveType == DriveType.Network) return true;
            var format = drive.DriveFormat.ToLowerInvariant();
            return format is "smbfs" or "afpfs" or "nfs" or "webdav" or "cifs";
        }
        catch { return false; }
    }

    // Small notes this PC keeps about a company (who signed in last ...)
    public static string NotesFolder(string dataDir, string companyId) => Path.Combine(dataDir, "company-notes", companyId);

    public static string SafeFileName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string((name ?? "").Trim().Select(ch => bad.Contains(ch) ? '-' : ch).ToArray()).Trim(' ', '.');
        if (s.Length > 60) s = s[..60].Trim();
        return s.Length == 0 ? "Company" : s;
    }

    // ---------- from older versions ----------

    // Older versions kept one company directly in C:\ProgramData\ChequeSystem, and a preview kept companies in
    // ...\Companies\<id>\. Both become company files in the default folder. Safe to call every start.
    // Both the program and the server call it, so they take turns. Returns the company files made.
    // problems: one line per company that could not be moved (it stays where it was and is tried again next time)
    public static List<string> MigrateOldLayouts(string dataDir, List<string>? problems = null)
    {
        var made = new List<string>();
        var root = Path.Combine(dataDir, "Companies");
        var legacy = File.Exists(Path.Combine(dataDir, "cheque.db")) || File.Exists(Path.Combine(dataDir, "cheque.keys"));
        if (!legacy && !Directory.Exists(root)) return made;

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
            catch { /* made by the server under another account: the checks below still hold */ }

            if (File.Exists(Path.Combine(dataDir, "cheque.db")) || File.Exists(Path.Combine(dataDir, "cheque.keys")))
            {
                try { made.Add(MoveCompany(dataDir, "My company", dataDir)); }
                catch (Exception ex) { problems?.Add("My company: " + ex.Message); }
            }

            if (Directory.Exists(root))
            {
                foreach (var dir in Directory.GetDirectories(root))
                {
                    if (!File.Exists(Path.Combine(dir, "cheque.db")) && !File.Exists(Path.Combine(dir, "cheque.keys"))) continue;
                    var name = ReadOldName(dir) ?? Path.GetFileName(dir);
                    try
                    {
                        made.Add(MoveCompany(dir, name, dataDir));
                        try { Directory.Delete(dir, true); } catch { }       // only company.json was left
                    }
                    catch (Exception ex) { problems?.Add(name + ": " + ex.Message); }
                }
                try { if (!Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root); } catch { }
            }
            return made;
        }
        finally
        {
            if (mine) try { gate!.ReleaseMutex(); } catch { }
            gate?.Dispose();
        }
    }

    private static string MoveCompany(string fromDir, string name, string dataDir)
    {
        // The shared Documents folder; if Windows does not allow it, the program's own data folder
        var target = DefaultFolder;
        try { Directory.CreateDirectory(target); }
        catch (Exception)
        {
            target = Path.Combine(dataDir, "Company Files");
            Directory.CreateDirectory(target);
        }
        var safe = SafeFileName(name);
        var file = Path.Combine(target, safe + Extension);
        for (var n = 2; File.Exists(file) || File.Exists(file + ".keys"); n++)
            file = Path.Combine(target, $"{safe} ({n}){Extension}");
        var c = FromFile(file);

        var plan = new List<(string From, string To)>
        {
            (Path.Combine(fromDir, "cheque.db"), c.DbFile),
            (Path.Combine(fromDir, "cheque.db-wal"), c.DbFile + "-wal"),
            (Path.Combine(fromDir, "cheque.db-shm"), c.DbFile + "-shm"),
            (Path.Combine(fromDir, "cheque.keys"), c.KeyFile)
        };
        // Older copies kept by restores and the key rescue (cheque.db.before-restore-..., cheque.keys.recovered ...)
        plan.AddRange(Directory.GetFiles(fromDir, "cheque.db.*").Select(f => (f, c.DbFile + Path.GetFileName(f)["cheque.db".Length..])));
        plan.AddRange(Directory.GetFiles(fromDir, "cheque.keys.*").Select(f => (f, c.KeyFile + Path.GetFileName(f)["cheque.keys".Length..])));

        // All or nothing: if a file is in use, everything moved so far goes back
        var moved = new List<(string From, string To)>();
        try
        {
            foreach (var (from, to) in plan)
            {
                if (!File.Exists(from)) continue;
                try { File.Move(from, to); }
                catch (Exception ex) { throw new IOException($"{ex.Message} (moving {from} to {to})", ex); }
                moved.Add((from, to));
            }
        }
        catch
        {
            foreach (var (from, to) in Enumerable.Reverse(moved))
                try { File.Move(to, from); } catch { }
            throw;
        }

        var notes = NotesFolder(dataDir, c.Id);
        foreach (var note in new[] { "last_user.txt", "failed_logins.txt", "restore_note.txt" })
        {
            var from = Path.Combine(fromDir, note);
            if (!File.Exists(from)) continue;
            try { Directory.CreateDirectory(notes); File.Move(from, Path.Combine(notes, note), true); } catch { }
        }

        var backups = Path.Combine(fromDir, "backups");
        if (Directory.Exists(backups))
            try { Directory.Move(backups, c.BackupFolder); } catch { /* the old backups stay where they are */ }

        return c.File;
    }

    private static string? ReadOldName(string dir)
    {
        try
        {
            var file = Path.Combine(dir, "company.json");
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() : null;
        }
        catch { return null; }
    }
}

// The companies the main PC shares with the office (like QuickBooks Database Server Manager's scanned folders).
// Kept in C:\ProgramData\ChequeSystem\shared-companies.json. Each gets an id that never changes.
public static class SharedCompanies
{
    private record Entry(string Id, string File);

    private static string ListFile(string dataDir) => Path.Combine(dataDir, "shared-companies.json");

    public static List<CompanyInfo> List(string dataDir)
        => Load(dataDir)
            .Select(e => CompanyFiles.FromFile(e.File, e.Id))
            .Where(CompanyFiles.Exists)
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static CompanyInfo? Find(string dataDir, string? id)
        => string.IsNullOrEmpty(id) ? null : List(dataDir).FirstOrDefault(c => c.Id == id);

    public static bool IsShared(string dataDir, string file)
    {
        var full = Path.GetFullPath(file);
        return Load(dataDir).Any(e => string.Equals(e.File, full, StringComparison.OrdinalIgnoreCase));
    }

    // Adds a company file to the shared list (or returns it if it is already there)
    public static CompanyInfo Register(string dataDir, string file)
    {
        var full = Path.GetFullPath(CompanyFiles.WithExtension(file));
        var entries = Load(dataDir);
        var known = entries.FirstOrDefault(e => string.Equals(e.File, full, StringComparison.OrdinalIgnoreCase));
        if (known != null) return CompanyFiles.FromFile(full, known.Id);

        var id = Guid.NewGuid().ToString("N")[..16];
        entries.Add(new Entry(id, full));
        Directory.CreateDirectory(dataDir);
        File.WriteAllText(ListFile(dataDir), JsonSerializer.Serialize(entries));
        return CompanyFiles.FromFile(full, id);
    }

    private static List<Entry> Load(string dataDir)
    {
        try
        {
            var f = ListFile(dataDir);
            return File.Exists(f) ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(f)) ?? new() : new();
        }
        catch { return new(); }
    }
}

// The small file next to a shared company file that tells other PCs where its server is (like QuickBooks' .ND file)
public record NdInfo(string Machine, List<string> Addresses, int Port, string Pin, string Company);

public static class NdFile
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static void Write(CompanyInfo c, NdInfo info)
    {
        try { File.WriteAllText(c.NdFile, JsonSerializer.Serialize(info, Json)); }
        catch { return; /* written again the next time the server starts */ }
        AllowNetworkRead(c.NdFile);
    }

    // The shared folder is closed to other PCs except for the .nd files (see ServerSharing): this one may be read.
    // Only works for whoever made the file (the server or the Admin); otherwise the right is already there.
    private static void AllowNetworkRead(string file)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "icacls.exe", $"\"{file}\" /grant *S-1-5-2:(R)")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (p == null) return;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(10_000);
        }
        catch { /* the Share step sets it as well */ }
    }

    public static NdInfo? Read(string ndFile)
    {
        try
        {
            return File.Exists(ndFile) ? JsonSerializer.Deserialize<NdInfo>(File.ReadAllText(ndFile), Json) : null;
        }
        catch { return null; }
    }
}
