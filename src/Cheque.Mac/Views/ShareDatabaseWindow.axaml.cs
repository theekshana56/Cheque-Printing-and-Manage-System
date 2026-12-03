using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Cheque.Data;

namespace Cheque.Mac.Views;

// On the main Mac (Admin): share the open company with the other office computers, or stop sharing
public partial class ShareDatabaseWindow : Window
{
    public ShareDatabaseWindow()
    {
        InitializeComponent();
        Opened += async (_, _) => await RefreshAsync();
    }

    private static bool ThisCompanyShared => SharedCompanies.IsShared(MacPaths.DataDir, MacPaths.DbFile);

    private async Task RefreshAsync()
    {
        // Sharing uses parts of macOS (background service, File Sharing): on Windows the Windows program shares
        if (!OperatingSystem.IsMacOS())
        {
            StatusText.Text = "Sharing from this program works on a Mac. On a Windows PC, share the company from the Windows " +
                              "Cheque System (Settings › Share this database).";
            StartButton.IsVisible = StopButton.IsVisible = FolderPanel.IsVisible = DetailsPanel.IsVisible = false;
            return;
        }

        var state = await Task.Run(MacSharing.Status);
        var running = state == MacSharing.State.Running;
        var shared = ThisCompanyShared;

        StatusText.Text = (running, shared) switch
        {
            (true, true) => "✓  Sharing is on. Other computers can open this company.",
            (true, false) => "Sharing is on for other companies, but not for this one yet.",
            _ when state == MacSharing.State.Stopped => "Sharing is set up but the server is not running. Click \"Start sharing\" to start it again.",
            _ => "Sharing is off. Only this Mac uses this company."
        };
        StatusText.Foreground = new SolidColorBrush(Color.Parse(running && shared ? "#067647" : "#475467"));

        if (running && shared)
        {
            var company = SharedCompanies.Register(MacPaths.DataDir, MacPaths.DbFile);
            FolderText.Text = company.Folder;
            WindowsPathText.Text = MacSharing.WindowsPath(company);
            MacPathText.Text = MacSharing.MacAddress;
        }
        FolderPanel.IsVisible = DetailsPanel.IsVisible = running && shared;

        StartButton.Content = running ? "Share this company too" : "Start sharing";
        StartButton.IsVisible = !(running && shared);
        StopButton.IsVisible = state != MacSharing.State.NotInstalled;

        if (!MacSharing.ExeFound && state == MacSharing.State.NotInstalled)
            Problem("The server part of the program was not found next to the program (" + MacSharing.ExePath + "). " +
                    "Install the Cheque System for Mac with the latest version, then try again.");
    }

    private void Problem(string text)
    {
        ProblemText.Text = "⚠  " + text;
        ProblemText.IsVisible = true;
    }

    private void SetBusy(bool busy) => StartButton.IsEnabled = StopButton.IsEnabled = CloseButton.IsEnabled = !busy;

    private async void Start_Click(object? sender, RoutedEventArgs e)
    {
        ProblemText.IsVisible = false;
        if (!MacSharing.ExeFound)
        {
            Problem("The server part of the program was not found next to the program. Install the Cheque System for Mac with the latest version, then try again.");
            return;
        }

        SetBusy(true);
        StatusText.Text = "Starting the server…";
        try
        {
            var company = SharedCompanies.Register(MacPaths.DataDir, MacPaths.DbFile);
            MacSharing.Protect(company);
            var startedAt = DateTime.UtcNow;
            if (await Task.Run(MacSharing.Status) != MacSharing.State.Running)
            {
                await Task.Run(() => MacSharing.Start());
                for (var i = 0; i < 30; i++)          // the server writes its details when it has started
                {
                    if (MacSharing.ReadInfo() is { } info && info.WrittenUtc >= startedAt.AddSeconds(-2) &&
                        await Task.Run(MacSharing.Status) == MacSharing.State.Running)
                        break;
                    await Task.Delay(1000);
                }
            }
            else await Task.Delay(500);

            if (await Task.Run(MacSharing.Status) != MacSharing.State.Running)
            {
                Problem("The server did not start. Look at the server log in ~/Library/Application Support/ChequeSystem/logs/server.log.");
                return;
            }

            MacSharing.WriteNdFiles();
            try { Db.Audit("SERVER_SHARING_ON", $"{company.Name} on {Environment.MachineName}"); } catch { }
        }
        catch (Exception ex) { Problem("Could not start sharing: " + ex.Message); }
        finally
        {
            SetBusy(false);
            await RefreshAsync();
        }
    }

    private void OpenSettings_Click(object? sender, RoutedEventArgs e) => MacSharing.OpenSharingSettings();

    private void ShowFolder_Click(object? sender, RoutedEventArgs e) => MacSharing.ShowInFinder(MacPaths.DbFile);

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private async void Stop_Click(object? sender, RoutedEventArgs e)
    {
        if (!await Dialogs.YesNo(this,
                "Stop sharing?\n\nThe other computers will not be able to work in the shared companies until sharing is started again. " +
                "Their work so far is safe on this Mac.", "Stop sharing", warning: true)) return;
        ProblemText.IsVisible = false;
        SetBusy(true);
        try
        {
            await Task.Run(MacSharing.Stop);
            try { Db.Audit("SERVER_SHARING_OFF", $"on {Environment.MachineName}"); } catch { }
            await Dialogs.Info(this, "The server was stopped. You can also turn File Sharing off in System Settings › General › Sharing.");
        }
        catch (Exception ex) { Problem("Could not stop sharing: " + ex.Message); }
        finally
        {
            SetBusy(false);
            await RefreshAsync();
        }
    }
}
