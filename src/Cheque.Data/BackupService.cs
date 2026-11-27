using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;

namespace Cheque.Data;

public class BackupInfo
{
    public int Format { get; set; } = 1;
    public DateTime CreatedUtc { get; set; }
    public string CreatedBy { get; set; } = "";
    public string Pc { get; set; } = "";
    public long LogEntries { get; set; }
    public string LogLastHash { get; set; } = "";
    public string DbSha256 { get; set; } = "";

    [JsonIgnore]
    public string CreatedText => CreatedUtc.ToLocalTime().ToString("dd MMM yyyy HH:mm");
}

public class BackupService
{
    private const string DbName = "cheque.db";
    private const string KeyName = "cheque.keys";
    private const string ManifestName = "manifest.json";

    private readonly string _dbFile;
    private readonly string _keyFile;
    private readonly string _keyHex;
    private readonly string _user;

    public BackupService(string dbFile, string keyFile, string keyHex, string user)
    {
        _dbFile = dbFile;
        _keyFile = keyFile;
        _keyHex = keyHex;
        _user = user;
    }

    /// <summary>Writes one backup file. The database inside is still encrypted with the same key.</summary>
    // kind: "automatic" for the backup made by itself at sign-out; null for one made by hand
    public BackupInfo CreateBackup(string zipPath, string? kind = null)
    {
        var temp = Directory.CreateTempSubdirectory("cheque-backup-").FullName;
        try
        {
            var copy = Path.Combine(temp, DbName);
            var info = new BackupInfo { CreatedUtc = DateTime.UtcNow, CreatedBy = _user, Pc = Environment.MachineName };

            using (var source = new DbConnectionFactory(_dbFile).Open(_keyHex))
            {
                info.LogEntries = source.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log");
                info.LogLastHash = source.ExecuteScalar<string?>(
                    "SELECT hash FROM audit_log ORDER BY id DESC LIMIT 1") ?? "GENESIS";

                // SQLite's own online backup: a consistent copy even while the app is open
                using var destination = new DbConnectionFactory(copy).Open(_keyHex);
                source.BackupDatabase(destination);
            }

            info.DbSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(copy)));
            File.Copy(_keyFile, Path.Combine(temp, KeyName));
            File.WriteAllText(Path.Combine(temp, ManifestName),
                              JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true }));

            var part = zipPath + ".part";
            if (File.Exists(part)) File.Delete(part);
            ZipFile.CreateFromDirectory(temp, part, CompressionLevel.Fastest, false);
            File.Move(part, zipPath, true);

            using (var live = new DbConnectionFactory(_dbFile).Open(_keyHex))
                new AuditWriter(live).Write(_user, "BACKUP_CREATED",
                    (kind == null ? "" : kind + ": ") + $"{Path.GetFileName(zipPath)} ({info.LogEntries} log entries)");

            return info;
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { /* leftover temp files are harmless */ }
        }
    }

    /// <summary>Checks that a file is a complete, undamaged backup. Throws InvalidDataException if not.</summary>
    public static BackupInfo Inspect(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);

        var manifest = zip.GetEntry(ManifestName);
        var db = zip.GetEntry(DbName);
        var keys = zip.GetEntry(KeyName);
        if (manifest == null || db == null || keys == null)
            throw new InvalidDataException("This file is not a Cheque System backup.");

        BackupInfo? info;
        using (var s = manifest.Open()) info = JsonSerializer.Deserialize<BackupInfo>(s);
        if (info == null) throw new InvalidDataException("This file is not a Cheque System backup.");

        string actual;
        using (var s = db.Open()) actual = Convert.ToHexString(SHA256.HashData(s));
        if (!string.Equals(actual, info.DbSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("This backup is damaged and cannot be used.");

        return info;
    }

    /// <summary>
    /// Puts the backup's files into the data folder. The current files are renamed, never deleted.
    /// The app must be closed afterwards and started again. Returns the renamed files.
    /// </summary>
    public static string[] Restore(string zipPath, string dataDir)
        => Restore(zipPath, Path.Combine(dataDir, DbName), Path.Combine(dataDir, KeyName));

    // Puts the backup back as this company file (dbFile) and its users file (keyFile)
    public static string[] Restore(string zipPath, string dbFile, string keyFile)
    {
        Inspect(zipPath);
        Directory.CreateDirectory(Path.GetDirectoryName(dbFile)!);
        var targets = new Dictionary<string, string> { [DbName] = dbFile, [KeyName] = keyFile };

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var temp = Directory.CreateTempSubdirectory("cheque-restore-").FullName;
        try
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var name in new[] { DbName, KeyName })
                    zip.GetEntry(name)!.ExtractToFile(Path.Combine(temp, name), true);
            }

            var setAside = new List<string>();
            foreach (var name in new[] { DbName, KeyName })
            {
                var target = targets[name];
                if (File.Exists(target))
                {
                    var moved = $"{target}.before-restore-{stamp}";
                    File.Move(target, moved);
                    setAside.Add(moved);
                }
                // The old database's -wal/-shm files must never be left next to the restored database:
                // SQLite would apply them to it and damage it. They go aside with the old database.
                if (target == dbFile)
                {
                    foreach (var extra in DbConnectionFactory.CompanionFiles(target))
                        if (File.Exists(extra))
                            File.Move(extra, $"{target}.before-restore-{stamp}{extra.Substring(target.Length)}", true);
                }
                File.Move(Path.Combine(temp, name), target);
            }
            return setAside.ToArray();
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
        }
    }

    /// <summary>When the last backup was made (UTC), or null if there never was one.</summary>
    public static DateTime? LastBackupUtc(System.Data.IDbConnection conn)
    {
        var at = conn.ExecuteScalar<string?>("SELECT MAX(at) FROM audit_log WHERE action = 'BACKUP_CREATED'");
        return at == null
            ? null
            : DateTime.Parse(at, System.Globalization.CultureInfo.InvariantCulture,
                             System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime();
    }
}