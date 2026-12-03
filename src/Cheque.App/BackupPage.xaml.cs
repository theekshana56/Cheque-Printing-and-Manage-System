using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cheque.Data;
using Microsoft.Win32;

namespace Cheque.App;

public partial class BackupPage : UserControl
{
    public BackupPage() { InitializeComponent(); }

    private static BackupService Service() =>
        new(AppPaths.DbFile, AppPaths.KeyFile, Session.KeyHex, Session.UserName);

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        // The data is on the main PC: backups are made there
        if (ServerConnection.IsOn)
        {
            Content = new TextBlock
            {
                Text = "This PC uses the data on the main PC (" + ServerConnection.ServerName + ").\n\n" +
                       "Backups are made and restored on the main PC. Sign in there to make a backup or change the automatic backups.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 14,
                Margin = new Thickness(32)
            };
            return;
        }

        var isAdmin = Session.Role == "admin";
        RestoreCard.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        AutoSettings.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;   // the Accountant sees the status only

        foreach (var w in AutoBackupSettings.Whens)
            WhenCombo.Items.Add(new ComboBoxItem { Content = AutoBackupSettings.WhenLabel(w), Tag = w });
        foreach (var k in AutoBackupSettings.KeepChoices)
            KeepCombo.Items.Add(new ComboBoxItem { Content = $"{k} backups", Tag = k });

        await ShowAuto();
        await ShowLast();
    }

    // ===== Automatic backup =====

    private async Task ShowAuto()
    {
        try
        {
            var (s, list) = await Task.Run(() =>
            {
                var svc = AutoBackupRunner.Service();
                return (svc.Load(), svc.List());
            });

            AutoOnCheck.IsChecked = s.On;
            Pick(WhenCombo, s.When);
            Pick(KeepCombo, s.Keep);
            FolderBox.Text = s.Folder;
            CopyBox.Text = s.CopyFolder ?? "";

            AutoBadgeText.Text = s.On ? "Active" : "Off";
            var newest = list.Count > 0 ? list[0] : null;
            AutoStatus.Text = !s.On
                ? "Automatic backup is off. Turn it on so a backup is made every time someone signs out."
                : $"{AutoBackupSettings.WhenLabel(s.When)}.  {list.Count} automatic {(list.Count == 1 ? "backup" : "backups")} kept" +
                  (newest == null ? "." : $", the latest on {newest.LastWriteTime:dd MMM yyyy HH:mm}.");
        }
        catch (Exception ex) { Say(AutoMessage, "Could not load the automatic backup settings: " + ex.Message, true); }
    }

    private static void Pick(ComboBox box, object value)
    {
        foreach (var item in box.Items)
            if (item is ComboBoxItem c && Equals(c.Tag, value)) { box.SelectedItem = c; return; }
        if (box.Items.Count > 0 && box.SelectedIndex < 0) box.SelectedIndex = 0;
    }

    private static string? ChooseFolder(string start)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the backups" };
        if (Directory.Exists(start)) dialog.InitialDirectory = start;
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ChooseFolder(FolderBox.Text) is string f) FolderBox.Text = f;
    }

    private void BrowseCopy_Click(object sender, RoutedEventArgs e)
    {
        if (ChooseFolder(CopyBox.Text) is string f) CopyBox.Text = f;
    }

    private void ClearCopy_Click(object sender, RoutedEventArgs e) => CopyBox.Clear();

    private async void SaveAuto_Click(object sender, RoutedEventArgs e)
    {
        if (Session.Role != "admin") return;
        var s = new AutoBackupSettings
        {
            On = AutoOnCheck.IsChecked == true,
            When = (WhenCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? AutoBackupSettings.EveryTime,
            Keep = (KeepCombo.SelectedItem as ComboBoxItem)?.Tag as int? ?? AutoBackupSettings.DefaultKeep,
            Folder = FolderBox.Text,
            CopyFolder = CopyBox.Text
        };
        try
        {
            await Task.Run(() => AutoBackupRunner.Service().Save(s));
            var sameDrive = string.IsNullOrWhiteSpace(s.CopyFolder) &&
                            string.Equals(Path.GetPathRoot(FolderBox.Text), Path.GetPathRoot(AppPaths.DataDir),
                                          StringComparison.OrdinalIgnoreCase);
            Say(AutoMessage, "Saved." + (sameDrive
                ? "\n\u26A0 The backups are on the same drive as your data. Add a second copy on a USB drive or network folder, so a broken drive does not take both."
                : ""), sameDrive);
            await ShowAuto();
        }
        catch (Exception ex) { Say(AutoMessage, ex.Message, true); }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = string.IsNullOrWhiteSpace(FolderBox.Text) ? AutoBackupRunner.DefaultFolder : FolderBox.Text;
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start("explorer.exe", $"\"{folder}\"");
        }
        catch (Exception ex) { Say(AutoMessage, "Could not open the folder: " + ex.Message, true); }
    }

    private async Task ShowLast()
    {
        var last = await Task.Run(() =>
        {
            using var c = AppDb.Open();
            return BackupService.LastBackupUtc(c);
        });

        if (last == null) { LastText.Text = "No backup has been made yet."; return; }

        var days = (int)(DateTime.UtcNow - last.Value).TotalDays;
        LastText.Text = $"{last.Value.ToLocalTime():dd MMM yyyy HH:mm}  ({(days == 0 ? "today" : days + (days == 1 ? " day ago" : " days ago"))})";
    }

    private void Say(TextBlock target, string text, bool error)
    {
        target.Text = text;
        target.Foreground = new SolidColorBrush(error ? Color.FromRgb(0xB4, 0x23, 0x18)
                                                      : Color.FromRgb(0x06, 0x76, 0x47));
    }

    private async void Backup_Click(object sender, RoutedEventArgs e)
    {
        if (!Perms.Check(Cheque.Core.Permissions.BackupMake, this)) return;
        var dialog = new SaveFileDialog
        {
            FileName = $"ChequeBackup-{DateTime.Now:yyyy-MM-dd-HHmm}.cqb",
            Filter = "Cheque System backup (*.cqb)|*.cqb",
            DefaultExt = ".cqb"
        };
        if (dialog.ShowDialog() != true) return;

        var path = dialog.FileName;
        BackupButton.IsEnabled = false;
        Say(BackupMessage, "Creating the backup…", false);
        try
        {
            var info = await Task.Run(() => Service().CreateBackup(path));

            var sameDrive = string.Equals(Path.GetPathRoot(path), Path.GetPathRoot(AppPaths.DataDir),
                                          StringComparison.OrdinalIgnoreCase);
            Say(BackupMessage,
                $"Saved to {path} ({info.LogEntries} log entries)." +
                (sameDrive ? "\n⚠ This is the same drive as your data. Please also copy it to a USB drive or another computer." : ""),
                sameDrive);
            await ShowLast();
        }
        catch (Exception ex)
        {
            Say(BackupMessage, "The backup failed: " + ex.Message, true);
        }
        finally { BackupButton.IsEnabled = true; }
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (Session.Role != "admin") return;

        var dialog = new OpenFileDialog { Filter = "Cheque System backup (*.cqb)|*.cqb" };
        if (dialog.ShowDialog() != true) return;

        BackupInfo info;
        try { info = BackupService.Inspect(dialog.FileName); }
        catch (Exception ex)
        {
            MessageBox.Show(ex is InvalidDataException ? ex.Message : "Could not read this file: " + ex.Message,
                            "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var answer = MessageBox.Show(
            $"Restore this backup?\n\nMade: {info.CreatedText} by {info.CreatedBy} on {info.Pc}\n" +
            $"Log entries: {info.LogEntries}\n\n" +
            "Everything done after that time will NOT be in the restored data. Your current files are kept aside, not deleted.\n\n" +
            "The app will close. Open it again and sign in with the passwords that were in use when this backup was made.",
            "Restore a backup", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            var path = dialog.FileName;
            var (dbFile, keyFile) = (AppPaths.DbFile, AppPaths.KeyFile);
            var aside = await Task.Run(() => BackupService.Restore(path, dbFile, keyFile));
            RestoreNote.Write($"Restored \"{Path.GetFileName(path)}\" made {info.CreatedText} ({info.LogEntries} log entries) " +
                              $"by {Session.UserName}. Earlier files kept as: {string.Join(", ", aside.Select(Path.GetFileName))}.");

            MessageBox.Show("The backup was restored. The app will now close. Open it again and sign in.",
                            "Cheque System", MessageBoxButton.OK, MessageBoxImage.Information);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not restore: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}