using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Cheque.Data;

namespace Cheque.Mac.Views;

// Back up now, restore (Admin), and the automatic backup settings (Admin; the Accountant sees the status).
// The backup files are the same as on Windows, so either computer can restore the other's backups.
public partial class BackupView : UserControl
{
    private static readonly FilePickerFileType BackupType = new("Cheque System backup") { Patterns = new[] { "*.cqb" } };

    public BackupView()
    {
        InitializeComponent();
        if (ServerConnection.IsOn)
        {
            // The data is on the main PC: backups are made there
            Content = new TextBlock
            {
                Text = "This Mac uses the data on the main PC (" + ServerConnection.ServerName + ").\n\n" +
                       "Backups are made and restored on the main PC. Sign in there to make a backup or change the automatic backups.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 14
            };
            return;
        }
        RestoreCard.IsVisible = Session.IsAdmin;
        AutoSettings.IsVisible = Session.IsAdmin;
        WhenCombo.ItemsSource = AutoBackupSettings.Whens.Select(AutoBackupSettings.WhenLabel).ToList();
        KeepCombo.ItemsSource = AutoBackupSettings.KeepChoices.Select(k => $"{k} backups").ToList();
        AttachedToVisualTree += async (_, _) =>
        {
            await ShowAuto();
            await ShowLast();
        };
    }

    private Window Owner => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("No window.");

    private static BackupService Service() => new(MacPaths.DbFile, MacPaths.KeyFile, Session.KeyHex, Session.UserName);

    private static void Say(TextBlock target, string text, bool error)
    {
        target.Text = text;
        target.Foreground = new SolidColorBrush(Color.Parse(error ? "#B42318" : "#067647"));
    }

    // True when two paths are on the same disk (a backup there does not survive the disk failing)
    private static bool SameDisk(string a, string b)
    {
        try
        {
            static DriveInfo? Drive(string p) => DriveInfo.GetDrives()
                .Where(d => Path.GetFullPath(p).StartsWith(d.RootDirectory.FullName, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d => d.RootDirectory.FullName.Length).FirstOrDefault();
            var da = Drive(a);
            var db = Drive(b);
            return da != null && db != null && da.RootDirectory.FullName == db.RootDirectory.FullName;
        }
        catch { return false; }
    }

    // ===== Automatic backup =====

    private async Task ShowAuto()
    {
        try
        {
            var (s, list) = await Task.Run(() =>
            {
                var svc = AutoBackup.Service();
                return (svc.Load(), svc.List());
            });
            AutoOnCheck.IsChecked = s.On;
            WhenCombo.SelectedIndex = Math.Max(0, Array.IndexOf(AutoBackupSettings.Whens, s.When));
            KeepCombo.SelectedIndex = Math.Max(0, Array.IndexOf(AutoBackupSettings.KeepChoices, s.Keep));
            var usable = AutoBackup.UsableHere(s.Folder);
            FolderBox.Text = usable ? s.Folder : AutoBackup.DefaultFolder;
            CopyBox.Text = AutoBackup.UsableHere(s.CopyFolder) ? s.CopyFolder : "";

            AutoBadgeText.Text = s.On ? "Active" : "Off";
            var newest = list.Count > 0 ? list[0] : null;
            AutoStatus.Text = !s.On
                ? "Automatic backup is off. Turn it on so a backup is made every time someone signs out."
                : !usable
                    ? "⚠ The backup folder was chosen on a Windows PC (" + s.Folder + "). Choose a folder on this Mac and click Save."
                    : $"{AutoBackupSettings.WhenLabel(s.When)}.  {list.Count} automatic {(list.Count == 1 ? "backup" : "backups")} kept" +
                      (newest == null ? "." : $", the latest on {newest.LastWriteTime:dd MMM yyyy HH:mm}.");
        }
        catch (Exception ex) { Say(AutoMessage, "Could not load the automatic backup settings: " + ex.Message, true); }
    }

    private async Task<string?> ChooseFolder(string title)
    {
        var folders = await Owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    private async void BrowseFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (await ChooseFolder("Choose a folder for the backups") is string f) FolderBox.Text = f;
    }

    private async void BrowseCopy_Click(object? sender, RoutedEventArgs e)
    {
        if (await ChooseFolder("Choose a folder for the second copy") is string f) CopyBox.Text = f;
    }

    private void ClearCopy_Click(object? sender, RoutedEventArgs e) => CopyBox.Text = "";

    private async void SaveAuto_Click(object? sender, RoutedEventArgs e)
    {
        if (!Session.IsAdmin) return;
        var s = new AutoBackupSettings
        {
            On = AutoOnCheck.IsChecked == true,
            When = AutoBackupSettings.Whens[Math.Max(0, WhenCombo.SelectedIndex)],
            Keep = AutoBackupSettings.KeepChoices[Math.Max(0, KeepCombo.SelectedIndex)],
            Folder = FolderBox.Text ?? "",
            CopyFolder = CopyBox.Text
        };
        try
        {
            await Task.Run(() => AutoBackup.Service().Save(s));
            var sameDisk = string.IsNullOrWhiteSpace(s.CopyFolder) && SameDisk(FolderBox.Text ?? "", MacPaths.DbFile);
            Say(AutoMessage, "Saved." + (sameDisk
                ? "\n⚠ The backups are on the same disk as your data. Add a second copy on a USB drive or network folder, so a broken disk does not take both."
                : ""), sameDisk);
            await ShowAuto();
        }
        catch (Exception ex) { Say(AutoMessage, ex.Message, true); }
    }

    private void OpenFolder_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folder = string.IsNullOrWhiteSpace(FolderBox.Text) ? AutoBackup.DefaultFolder : FolderBox.Text!;
            Directory.CreateDirectory(folder);
            if (OperatingSystem.IsMacOS()) Process.Start("open", new[] { folder });
            else Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) { Say(AutoMessage, "Could not open the folder: " + ex.Message, true); }
    }

    // ===== Back up now =====

    private async Task ShowLast()
    {
        try
        {
            var last = await Task.Run(() =>
            {
                using var c = Db.Open();
                return BackupService.LastBackupUtc(c);
            });
            if (last == null) { LastText.Text = "No backup has been made yet."; return; }
            var days = (int)(DateTime.UtcNow - last.Value).TotalDays;
            LastText.Text = $"{last.Value.ToLocalTime():dd MMM yyyy HH:mm}  ({(days == 0 ? "today" : days + (days == 1 ? " day ago" : " days ago"))})";
        }
        catch (Exception ex) { LastText.Text = "Could not read: " + ex.Message; }
    }

    private async void Backup_Click(object? sender, RoutedEventArgs e)
    {
        if (!Perms.Allowed(Cheque.Core.Permissions.BackupMake, Owner)) return;
        var path = await Files.PickSave(Owner, "Save the backup", $"ChequeBackup-{DateTime.Now:yyyy-MM-dd-HHmm}.cqb", "cqb", BackupType);
        if (path == null) return;

        BackupButton.IsEnabled = false;
        Say(BackupMessage, "Creating the backup…", false);
        try
        {
            var info = await Task.Run(() => Service().CreateBackup(path));
            var sameDisk = SameDisk(path, MacPaths.DbFile);
            Say(BackupMessage, $"Saved to {path} ({info.LogEntries} log entries)." +
                (sameDisk ? "\n⚠ This is the same disk as your data. Please also copy it to a USB drive or another computer." : ""), sameDisk);
            await ShowLast();
        }
        catch (Exception ex) { Say(BackupMessage, "The backup failed: " + ex.Message, true); }
        finally { BackupButton.IsEnabled = true; }
    }

    // ===== Restore (Admin) =====

    private async void Restore_Click(object? sender, RoutedEventArgs e)
    {
        if (!Session.IsAdmin) return;
        var path = await Files.PickOpen(Owner, "Choose the backup to restore", BackupType);
        if (path == null) return;

        BackupInfo info;
        try { info = BackupService.Inspect(path); }
        catch (Exception ex)
        {
            await Dialogs.Warn(Owner, ex is InvalidDataException ? ex.Message : "Could not read this file: " + ex.Message);
            return;
        }

        if (!await Dialogs.YesNo(Owner,
                $"Restore this backup?\n\nMade: {info.CreatedText} by {info.CreatedBy} on {info.Pc}\nLog entries: {info.LogEntries}\n\n" +
                "Everything done after that time will NOT be in the restored data. Your current files are kept aside, not deleted.\n\n" +
                "The program will close. Open it again and sign in with the passwords that were in use when this backup was made.",
                "Restore a backup", warning: true)) return;

        try
        {
            var (dbFile, keyFile) = (MacPaths.DbFile, MacPaths.KeyFile);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();          // nothing may keep the old file open
            var aside = await Task.Run(() => BackupService.Restore(path, dbFile, keyFile));
            RestoreNote.Write($"Restored \"{Path.GetFileName(path)}\" made {info.CreatedText} ({info.LogEntries} log entries) " +
                              $"by {Session.UserName}. Earlier files kept as: {string.Join(", ", aside.Select(Path.GetFileName))}.");
            await Dialogs.Info(Owner, "The backup was restored. The program will now close. Open it again and sign in.");
            if (Owner is MainWindow main) main.CloseAfterRestore();
        }
        catch (Exception ex) { await Dialogs.Warn(Owner, "Could not restore: " + ex.Message); }
    }
}
