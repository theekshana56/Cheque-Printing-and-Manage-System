using System.Data;
using Cheque.Data;
using Dapper;
using Xunit;

public class AutoBackupTests
{
    private static readonly string Key = new('c', 64);

    private static (string Dir, AutoBackupService Auto, BackupService Backup, Func<IDbConnection> Open) Setup()
    {
        var dir = Directory.CreateTempSubdirectory("cheque-auto-").FullName;
        var db = Path.Combine(dir, "cheque.db");
        var keys = Path.Combine(dir, "cheque.keys");
        File.WriteAllBytes(keys, new byte[] { 9, 9, 9 });
        var factory = new DbConnectionFactory(db);
        using (var c = factory.Open(Key)) Migrator.Run(c);
        Func<IDbConnection> open = () => factory.Open(Key);

        return (dir, new AutoBackupService(open, "admin", Path.Combine(dir, "backups")),
                new BackupService(db, keys, Key, "admin"), open);
    }

    [Fact]
    public void It_is_on_by_default_and_backs_up_at_every_sign_out()
    {
        var s = Setup();
        var settings = s.Auto.Load();
        Assert.True(settings.On);
        Assert.Equal(AutoBackupSettings.EveryTime, settings.When);
        Assert.Equal(Path.Combine(s.Dir, "backups"), settings.Folder);
        Assert.Equal(6, settings.Keep);                             // the newest 6 are kept
        Assert.True(s.Auto.IsDue(DateTime.Now));
        Assert.True(s.Auto.IsDue(DateTime.Now));
    }

    [Fact]
    public void Every_third_time_and_once_a_day_are_counted_right()
    {
        var s = Setup();
        s.Auto.Save(new AutoBackupSettings { When = AutoBackupSettings.EveryThird, Folder = Path.Combine(s.Dir, "b"), Keep = 10 });
        Assert.Equal(new[] { false, false, true, false, false, true },
                     Enumerable.Range(0, 6).Select(_ => s.Auto.IsDue(DateTime.Now)).ToArray());

        s.Auto.Save(new AutoBackupSettings { When = AutoBackupSettings.Daily, Folder = Path.Combine(s.Dir, "b"), Keep = 10 });
        Assert.True(s.Auto.IsDue(DateTime.Now));                   // no backup yet today
        Assert.True(s.Auto.Run(s.Backup, DateTime.Now).Done);
        Assert.False(s.Auto.IsDue(DateTime.Now));                  // already one today
        Assert.True(s.Auto.IsDue(DateTime.Now.AddDays(1)));        // tomorrow

        s.Auto.Save(new AutoBackupSettings { On = false, Folder = Path.Combine(s.Dir, "b"), Keep = 10 });
        Assert.False(s.Auto.IsDue(DateTime.Now));
    }

    [Fact]
    public void A_backup_is_made_checked_copied_and_old_automatic_ones_are_removed()
    {
        var s = Setup();
        var main = Path.Combine(s.Dir, "main");
        var copy = Path.Combine(s.Dir, "usb");
        s.Auto.Save(new AutoBackupSettings { Folder = main, CopyFolder = copy, Keep = 6 });
        Directory.CreateDirectory(main);
        File.WriteAllText(Path.Combine(main, "ChequeBackup-2026-11-01-0900.cqb"), "made by hand: never removed");

        var start = new DateTime(2026, 11, 26, 9, 0, 0);
        AutoBackupResult last = null!;
        for (var i = 0; i < 8; i++) last = s.Auto.Run(s.Backup, start.AddMinutes(i));

        Assert.True(last.Done);
        Assert.Null(last.Problem);
        Assert.Equal(6, Directory.GetFiles(main, AutoBackupService.FilePrefix + "*.cqb").Length);   // the 2 oldest removed
        Assert.Equal(6, Directory.GetFiles(copy, AutoBackupService.FilePrefix + "*.cqb").Length);
        Assert.False(File.Exists(Path.Combine(main, AutoBackupService.FilePrefix + "2026-11-26-090000.cqb")));
        Assert.True(File.Exists(Path.Combine(main, "ChequeBackup-2026-11-01-0900.cqb")));
        Assert.True(BackupService.Inspect(last.File!).LogEntries >= 1);            // the file reads back
        Assert.EndsWith("2026-11-26-090700.cqb", s.Auto.List()[0].Name);     // newest first

        using var c = s.Open();
        Assert.StartsWith("automatic:", c.ExecuteScalar<string>(
            "SELECT details FROM audit_log WHERE action = 'BACKUP_CREATED' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public void Wrong_settings_are_refused()
    {
        var s = Setup();
        var folder = Path.Combine(s.Dir, "same");
        Assert.Throws<InvalidOperationException>(() =>
            s.Auto.Save(new AutoBackupSettings { Folder = folder, CopyFolder = folder, Keep = 10 }));
        Assert.Throws<InvalidOperationException>(() =>
            s.Auto.Save(new AutoBackupSettings { Folder = "relative\\path", Keep = 10 }));
        Assert.Throws<InvalidOperationException>(() =>
            s.Auto.Save(new AutoBackupSettings { Folder = folder, Keep = 7 }));
    }
}
