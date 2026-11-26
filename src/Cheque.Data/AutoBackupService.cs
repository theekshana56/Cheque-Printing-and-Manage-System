using System.Data;
using System.Globalization;
using Dapper;

namespace Cheque.Data;

// How the automatic backup is set up
public class AutoBackupSettings
{
    public const string EveryTime = "EVERY";      // each time someone signs out or closes the program
    public const string EveryThird = "THIRD";     // every third time, like QuickBooks' default
    public const string Daily = "DAILY";          // the first sign-out of each day

    public static readonly string[] Whens = { EveryTime, EveryThird, Daily };
    public const int DefaultKeep = 6;
    public static readonly int[] KeepChoices = { 3, 6, 10, 20, 30 };

    public bool On { get; set; } = true;
    public string When { get; set; } = EveryTime;
    public string Folder { get; set; } = "";          // where automatic backups go
    public string? CopyFolder { get; set; }           // a second place (USB drive, network folder), optional
    public int Keep { get; set; } = DefaultKeep;      // how many automatic backups to keep in each folder

    public static string WhenLabel(string when) => when switch
    {
        EveryThird => "Every 3rd time someone signs out",
        Daily => "Once a day (the first sign-out of the day)",
        _ => "Every time someone signs out or closes the program"
    };
}

public class AutoBackupResult
{
    public bool Done { get; set; }
    public string? File { get; set; }
    public string? CopyFile { get; set; }
    public string? Problem { get; set; }       // something went wrong (the main backup may still be fine)
}

// QuickBooks-style automatic backup: when someone signs out or closes the program, a backup is made on its own,
// checked, and old automatic backups beyond the chosen number are removed. Hand-made backups are never touched.
public class AutoBackupService
{
    public const string FilePrefix = "ChequeBackup-auto-";

    private readonly Func<IDbConnection> _open;
    private readonly string _user;
    private readonly string _defaultFolder;

    public AutoBackupService(Func<IDbConnection> open, string user, string defaultFolder)
    {
        _open = open;
        _user = user;
        _defaultFolder = defaultFolder;
    }

    // ===== Settings =====

    public AutoBackupSettings Load()
    {
        using var conn = _open();
        var v = conn.Query<(string Key, string Value)>(
                "SELECT setting_key, setting_value FROM app_setting WHERE setting_key LIKE 'auto_backup_%'")
            .ToDictionary(r => r.Key, r => r.Value);

        string? Get(string k) => v.TryGetValue(k, out var s) && s.Length > 0 ? s : null;
        return new AutoBackupSettings
        {
            On = Get("auto_backup_on") != "0",
            When = Get("auto_backup_when") is string w && AutoBackupSettings.Whens.Contains(w) ? w : AutoBackupSettings.EveryTime,
            Folder = Get("auto_backup_folder") ?? _defaultFolder,
            CopyFolder = Get("auto_backup_copy_folder"),
            Keep = int.TryParse(Get("auto_backup_keep"), out var k) && AutoBackupSettings.KeepChoices.Contains(k)
                ? k : AutoBackupSettings.DefaultKeep
        };
    }

    public void Save(AutoBackupSettings s)
    {
        if (!AutoBackupSettings.Whens.Contains(s.When)) throw new InvalidOperationException("Choose when to back up.");
        if (!AutoBackupSettings.KeepChoices.Contains(s.Keep)) throw new InvalidOperationException("Choose how many backups to keep.");
        var folder = (s.Folder ?? "").Trim();
        if (folder.Length == 0) folder = _defaultFolder;
        if (!Path.IsPathFullyQualified(folder)) throw new InvalidOperationException("Choose a full folder path for the backups.");
        var copy = string.IsNullOrWhiteSpace(s.CopyFolder) ? null : s.CopyFolder.Trim();
        if (copy != null && !Path.IsPathFullyQualified(copy)) throw new InvalidOperationException("Choose a full folder path for the second copy.");
        if (copy != null && string.Equals(Path.GetFullPath(copy).TrimEnd('\\', '/'), Path.GetFullPath(folder).TrimEnd('\\', '/'),
                                          StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The second copy must go to a different folder, ideally another drive.");

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        void Set(string key, string value) => conn.Execute(
            @"INSERT INTO app_setting (setting_key, setting_value) VALUES (@key, @value)
              ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value", new { key, value }, tx);

        Set("auto_backup_on", s.On ? "1" : "0");
        Set("auto_backup_when", s.When);
        Set("auto_backup_folder", folder);
        Set("auto_backup_copy_folder", copy ?? "");
        Set("auto_backup_keep", s.Keep.ToString(CultureInfo.InvariantCulture));

        new AuditWriter(conn).Write(_user, "SETTINGS_CHANGED",
            !s.On ? "Automatic backup turned off"
                  : $"Automatic backup: {AutoBackupSettings.WhenLabel(s.When).ToLowerInvariant()}, to {folder}" +
                    (copy == null ? "" : $" and {copy}") + $", keeping the last {s.Keep}", tx);
        tx.Commit();
    }

    // ===== Is one due? =====

    // Called once at every sign-out or close. Counts the closes for "every 3rd time".
    public bool IsDue(DateTime now)
    {
        var s = Load();
        if (!s.On) return false;

        using var conn = _open();
        var count = (int.TryParse(conn.ExecuteScalar<string?>(
            "SELECT setting_value FROM app_setting WHERE setting_key = 'auto_backup_close_count'"), out var c) ? c : 0) + 1;
        conn.Execute(
            @"INSERT INTO app_setting (setting_key, setting_value) VALUES ('auto_backup_close_count', @value)
              ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value",
            new { value = count.ToString(CultureInfo.InvariantCulture) });

        switch (s.When)
        {
            case AutoBackupSettings.EveryThird:
                return count % 3 == 0;
            case AutoBackupSettings.Daily:
                var last = BackupService.LastBackupUtc(conn);
                return last == null || last.Value.ToLocalTime().Date < now.Date;
            default:
                return true;
        }
    }

    // ===== Making one =====

    public AutoBackupResult Run(BackupService backup, DateTime now)
    {
        var s = Load();
        var result = new AutoBackupResult();
        var name = $"{FilePrefix}{now:yyyy-MM-dd-HHmmss}.cqb";

        try
        {
            Directory.CreateDirectory(s.Folder);
            var path = Path.Combine(s.Folder, name);
            backup.CreateBackup(path, "automatic");
            BackupService.Inspect(path);              // read it back: a backup that cannot be read is no backup
            result.File = path;
            result.Done = true;
            Prune(s.Folder, s.Keep);
        }
        catch (Exception ex)
        {
            result.Problem = $"The automatic backup to {s.Folder} failed: {ex.Message}";
            return result;
        }

        if (s.CopyFolder != null)
        {
            try
            {
                if (!Directory.Exists(Path.GetPathRoot(s.CopyFolder) ?? s.CopyFolder))
                    throw new IOException("the drive is not connected");
                Directory.CreateDirectory(s.CopyFolder);
                var copy = Path.Combine(s.CopyFolder, name);
                File.Copy(result.File!, copy, true);
                result.CopyFile = copy;
                Prune(s.CopyFolder, s.Keep);
            }
            catch (Exception ex)
            {
                result.Problem = $"The backup was made, but the second copy to {s.CopyFolder} failed: {ex.Message}";
            }
        }
        return result;
    }

    // Removes the oldest automatic backups beyond 'keep'. Only files this service made are touched.
    public static int Prune(string folder, int keep)
    {
        if (!Directory.Exists(folder)) return 0;
        var old = new DirectoryInfo(folder).GetFiles(FilePrefix + "*.cqb")
                                          .OrderByDescending(f => f.Name)          // the name holds the date and time
                                          .Skip(Math.Max(1, keep))
                                          .ToList();
        var removed = 0;
        foreach (var f in old)
        {
            try { f.Delete(); removed++; }
            catch { /* in use or protected: try again next time */ }
        }
        return removed;
    }

    // The automatic backups in the main folder, newest first
    public List<FileInfo> List()
    {
        var folder = Load().Folder;
        return Directory.Exists(folder)
            ? new DirectoryInfo(folder).GetFiles(FilePrefix + "*.cqb").OrderByDescending(f => f.Name).ToList()
            : new List<FileInfo>();
    }
}
