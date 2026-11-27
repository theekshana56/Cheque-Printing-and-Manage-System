using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Cheque.Data;

namespace Cheque.App;

// On the main PC (Admin): share the open company file with the other office PCs, or stop sharing
public partial class ShareDatabaseWindow : Window
{
    public ShareDatabaseWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await RefreshAsync();
    }

    private static bool ThisCompanyShared => SharedCompanies.IsShared(AppPaths.DataDir, AppPaths.DbFile);

    private async Task RefreshAsync()
    {
        var state = await Task.Run(() => ServerSharing.Status());
        var running = state is ServerSharing.State.Running or ServerSharing.State.Starting;
        var shared = ThisCompanyShared;

        StatusText.Text = (running, shared) switch
        {
            (true, true) => "✓  Sharing is on. Other PCs can open this company.",
            (true, false) => "Sharing is on for other companies, but not for this one yet.",
            _ when state == ServerSharing.State.Stopped => "Sharing is set up but stopped. Click “Start sharing” to start it again.",
            _ => "Sharing is off. Only this PC uses this company."
        };
        StatusText.Foreground = running && shared
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x06, 0x76, 0x47))
            : (System.Windows.Media.Brush)FindResource("TextSecondaryBrush");

        if (running && shared)
        {
            PathText.Text = ServerSharing.NetworkPath(SharedCompanies.Register(AppPaths.DataDir, AppPaths.DbFile));
            DetailsPanel.Visibility = Visibility.Visible;
        }
        else DetailsPanel.Visibility = Visibility.Collapsed;

        StartButton.Content = running ? "Share this company too" : "Start sharing";
        StartButton.Visibility = running && shared ? Visibility.Collapsed : Visibility.Visible;
        StopButton.Visibility = state == ServerSharing.State.NotInstalled ? Visibility.Collapsed : Visibility.Visible;

        if (!ServerSharing.ExeFound && state == ServerSharing.State.NotInstalled)
            Problem("The server part of the program is not installed on this PC. Install the Cheque System with the latest installer, then try again.");
    }

    private void Problem(string text)
    {
        ProblemText.Text = "⚠  " + text;
        ProblemText.Visibility = Visibility.Visible;
    }

    private void SetBusy(bool busy)
    {
        Mouse.OverrideCursor = busy ? Cursors.Wait : null;
        StartButton.IsEnabled = StopButton.IsEnabled = CloseButton.IsEnabled = !busy;
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        ProblemText.Visibility = Visibility.Collapsed;
        if (!ServerSharing.ExeFound)
        {
            Problem("The server part of the program is not installed on this PC. Install the Cheque System with the latest installer, then try again.");
            return;
        }

        SetBusy(true);
        StatusText.Text = "Starting… Windows will ask for permission.";
        try
        {
            var company = SharedCompanies.Register(AppPaths.DataDir, AppPaths.DbFile);
            var wasRunning = await Task.Run(() => ServerSharing.Status()) == ServerSharing.State.Running;
            var startedAt = DateTime.UtcNow;

            var allowed = wasRunning
                ? await Task.Run(() => ServerSharing.ShareFolder(company.Folder))     // the server is already on: only share the folder
                : await Task.Run(() => ServerSharing.Start());
            if (!allowed)
            {
                Problem("Windows permission was not given, so nothing was changed.");
                return;
            }

            if (!wasRunning)
            {
                // The server writes its details when it has started
                for (var i = 0; i < 30; i++)
                {
                    if (ServerSharing.ReadInfo() is { } info && info.WrittenUtc >= startedAt.AddSeconds(-2) &&
                        await Task.Run(() => ServerSharing.Status()) == ServerSharing.State.Running)
                        break;
                    await Task.Delay(1000);
                }
            }

            if (await Task.Run(() => ServerSharing.Status()) != ServerSharing.State.Running)
            {
                Problem("The server did not start. Look at C:\\ProgramData\\ChequeSystem\\logs\\server.log, or restart the PC and try again.");
                return;
            }

            ServerSharing.WriteNdFiles();
            try { AppAudit.Write("SERVER_SHARING_ON", $"{company.Name} on {Environment.MachineName}"); } catch { }
        }
        catch (Exception ex) { Problem("Could not start sharing: " + ex.Message); }
        finally
        {
            SetBusy(false);
            await RefreshAsync();
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(PathText.Text); } catch { }
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Stop sharing?\n\nThe other PCs will not be able to work in the shared companies until sharing is started again. " +
            "Their work so far is safe on this PC.",
            "Stop sharing", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        ProblemText.Visibility = Visibility.Collapsed;
        SetBusy(true);
        try
        {
            if (!await Task.Run(() => ServerSharing.Stop()))
                Problem("Windows permission was not given, so nothing was changed.");
            else
                try { AppAudit.Write("SERVER_SHARING_OFF", $"on {Environment.MachineName}"); } catch { }
        }
        catch (Exception ex) { Problem("Could not stop sharing: " + ex.Message); }
        finally
        {
            SetBusy(false);
            await RefreshAsync();
        }
    }
}
