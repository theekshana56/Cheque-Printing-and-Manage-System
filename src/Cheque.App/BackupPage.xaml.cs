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
        RestoreCard.Visibility = Session.Role == "admin" ? Visibility.Visible : Visibility.Collapsed;
        await ShowLast();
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
            var aside = await Task.Run(() => BackupService.Restore(path, AppPaths.DataDir));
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