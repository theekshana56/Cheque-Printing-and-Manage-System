using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Cheque.Data;

namespace Cheque.App;

// Runs the automatic backup while showing a small "Backing up…" card. Closes by itself when it worked;
// stays open with an explanation when something went wrong.
public partial class BackupProgressWindow : Window
{
    private readonly Func<AutoBackupResult> _work;
    public AutoBackupResult? Result { get; private set; }

    public BackupProgressWindow(Func<AutoBackupResult> work)
    {
        InitializeComponent();
        _work = work;
        Loaded += async (_, _) => await RunAsync();
    }

    private async Task RunAsync()
    {
        var started = DateTime.Now;
        try { Result = await Task.Run(_work); }
        catch (Exception ex) { Result = new AutoBackupResult { Problem = "The automatic backup failed: " + ex.Message }; }

        Bar.Visibility = Visibility.Collapsed;
        if (Result.Done && Result.Problem == null)
        {
            TitleText.Text = "Backup saved";
            BodyText.Text = Result.CopyFile == null
                ? $"Saved to {Result.File}"
                : $"Saved to {Result.File}\nand copied to {Result.CopyFile}";
            IconText.Text = "";
            IconCircle.Background = new SolidColorBrush(Color.FromRgb(0xE7, 0xF6, 0xEC));
            IconText.Foreground = new SolidColorBrush(Color.FromRgb(0x02, 0x7A, 0x48));

            // Long enough to see that it worked, then out of the way
            var shown = DateTime.Now - started;
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(900, 1600 - shown.TotalMilliseconds)));
            Close();
            return;
        }

        TitleText.Text = Result.Done ? "Backup saved, with a problem" : "The automatic backup did not work";
        BodyText.Text = Result.Problem + "\n\nYour data is safe. Please make a backup by hand from the Backup page " +
                        "the next time you sign in, and check the backup folder in Backup → Automatic backup.";
        IconText.Text = "";
        IconCircle.Background = new SolidColorBrush(Color.FromRgb(0xFE, 0xF3, 0xF2));
        IconText.Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18));
        OkButton.Visibility = Visibility.Visible;
        OkButton.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Close();
}
