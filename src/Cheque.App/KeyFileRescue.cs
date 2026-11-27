using System;
using System.IO;
using System.Linq;
using System.Windows;
using Cheque.Data;
using Microsoft.Win32;

namespace Cheque.App;

// The data (cheque.db) is here but its key file (cheque.keys) is not. The program must never start a new setup
// over the data, because that would make it impossible to open. Instead it helps put the key file back.
public static class KeyFileRescue
{
    private const string Title = "Cheque System – key file missing";

    // True when the key file is back and the program can go on to sign-in
    public static bool Run()
    {
        // A key file sent by C-Range after an Admin reset (cheque.keys.recovered)
        var recovered = AppPaths.KeyFile + ".recovered";
        if (File.Exists(recovered))
        {
            var use = MessageBox.Show(
                "The key file is missing, but a recovered key file from C-Range was found:\n" + recovered +
                "\n\nUse it now? You then sign in as Admin with the temporary password C-Range gave you.",
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (use == MessageBoxResult.Yes)
            {
                try
                {
                    File.Move(recovered, AppPaths.KeyFile);
                    return true;
                }
                catch (Exception ex)
                {
                    MessageBox.Show("The recovered key file could not be put in place: " + ex.Message, Title,
                                    MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        var answer = MessageBox.Show(
            "The key file (cheque.keys) is missing, so your data cannot be opened.\n\n" +
            "Your data has NOT been deleted.\n\n" +
            "• If the file was moved or renamed, put it back next to the company file:\n   " + AppPaths.KeyFile + "\n" +
            "• Otherwise restore your latest backup (it contains the key file).\n\n" +
            "Choose a backup file now?",
            Title, MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return false;

        var backups = AppPaths.BackupFolder;
        var dialog = new OpenFileDialog
        {
            Title = "Choose a Cheque System backup",
            Filter = "Cheque System backup (*.cqb)|*.cqb",
            InitialDirectory = Directory.Exists(backups) ? backups : AppPaths.Company!.Folder
        };
        if (dialog.ShowDialog() != true) return false;

        try
        {
            var info = BackupService.Inspect(dialog.FileName);
            var aside = BackupService.Restore(dialog.FileName, AppPaths.DbFile, AppPaths.KeyFile);   // the current files are kept, renamed
            RestoreNote.Write($"Restored \"{Path.GetFileName(dialog.FileName)}\" made {info.CreatedText} ({info.LogEntries} log entries) " +
                              $"because the key file was missing. Earlier files kept as: {string.Join(", ", aside.Select(Path.GetFileName))}.");
            MessageBox.Show($"The backup made {info.CreatedText} was restored.\n\n" +
                            "Sign in with the passwords that were in use when it was made.",
                            Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show("That backup could not be restored: " + ex.Message + "\n\nYour data has not been changed.",
                            Title, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }
}
