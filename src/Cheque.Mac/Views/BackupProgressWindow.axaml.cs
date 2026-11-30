using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Cheque.Data;

namespace Cheque.Mac.Views;

// Runs the automatic backup while showing a small "Backing up…" card. Closes by itself when it worked;
// stays open with an explanation when something went wrong.
public partial class BackupProgressWindow : Window
{
    private readonly Func<AutoBackupResult> _work;
    public AutoBackupResult? Result { get; private set; }

    public BackupProgressWindow() : this(() => new AutoBackupResult()) { }

    public BackupProgressWindow(Func<AutoBackupResult> work)
    {
        InitializeComponent();
        _work = work;
        Opened += async (_, _) => await RunAsync();
    }

    private async Task RunAsync()
    {
        var started = DateTime.Now;
        try { Result = await Task.Run(_work); }
        catch (Exception ex) { Result = new AutoBackupResult { Problem = "The automatic backup failed: " + ex.Message }; }

        Bar.IsVisible = false;
        if (Result.Done && Result.Problem == null)
        {
            TitleText.Text = "✓  Backup saved";
            TitleText.Foreground = new SolidColorBrush(Color.Parse("#027A48"));
            BodyText.Text = Result.CopyFile == null ? $"Saved to {Result.File}" : $"Saved to {Result.File}\nand copied to {Result.CopyFile}";
            var shown = DateTime.Now - started;
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(900, 1600 - shown.TotalMilliseconds)));
            Close();
            return;
        }

        TitleText.Text = Result.Done ? "Backup saved, with a problem" : "The automatic backup did not work";
        TitleText.Foreground = new SolidColorBrush(Color.Parse("#B42318"));
        BodyText.Text = Result.Problem + "\n\nYour data is safe. Please make a backup by hand from the Backup page " +
                        "the next time you sign in, and check the backup folder there.";
        OkButton.IsVisible = true;
        OkButton.Focus();
    }

    private void Ok_Click(object? sender, RoutedEventArgs e) => Close();
}
