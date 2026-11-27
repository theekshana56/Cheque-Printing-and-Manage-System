using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace Cheque.App;

// On the main PC (Admin): start or stop sharing the data with the other office PCs
public partial class ShareDatabaseWindow : Window
{
    public ShareDatabaseWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        var state = await Task.Run(() => ServerSharing.Status());
        var info = ServerSharing.ReadInfo();
        var running = state is ServerSharing.State.Running or ServerSharing.State.Starting;

        StatusText.Text = state switch
        {
            ServerSharing.State.Running => "✓  Sharing is on. Other PCs can connect.",
            ServerSharing.State.Starting => "Sharing is starting…",
            ServerSharing.State.Stopped => "Sharing is set up but stopped. Click “Start sharing” to start it again.",
            _ => "Sharing is off. Only this PC uses this data."
        };
        StatusText.Foreground = running
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x06, 0x76, 0x47))
            : (System.Windows.Media.Brush)FindResource("TextSecondaryBrush");

        if (running && info != null)
        {
            var addresses = ServerSharing.Addresses();
            AddressText.Text = addresses.Length == 0 ? Environment.MachineName : string.Join("   or   ", addresses);
            CodeText.Text = info.PairingCode;
            DetailsPanel.Visibility = Visibility.Visible;
        }
        else DetailsPanel.Visibility = Visibility.Collapsed;

        StartButton.Visibility = state == ServerSharing.State.Running ? Visibility.Collapsed : Visibility.Visible;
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
            var startedAt = DateTime.UtcNow;
            if (!await Task.Run(() => ServerSharing.Start()))
            {
                Problem("Windows permission was not given, so nothing was changed.");
                return;
            }

            // The server writes its pairing code when it has started
            for (var i = 0; i < 30; i++)
            {
                if (ServerSharing.ReadInfo() is { } info && info.WrittenUtc >= startedAt.AddSeconds(-2) &&
                    await Task.Run(() => ServerSharing.Status()) == ServerSharing.State.Running)
                    break;
                await Task.Delay(1000);
            }

            if (await Task.Run(() => ServerSharing.Status()) != ServerSharing.State.Running)
                Problem("The server did not start. Look at C:\\ProgramData\\ChequeSystem\\logs\\server.log, or restart the PC and try again.");
            else
                try { AppAudit.Write("SERVER_SHARING_ON", $"on {Environment.MachineName}"); } catch { }
        }
        catch (Exception ex) { Problem("Could not start sharing: " + ex.Message); }
        finally
        {
            SetBusy(false);
            await RefreshAsync();
        }
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Stop sharing?\n\nThe other PCs will not be able to work until sharing is started again. Their work so far is safe on this PC.",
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
