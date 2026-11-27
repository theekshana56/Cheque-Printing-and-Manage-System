using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class UpdateWindow : Window
{
    private UpdateManifest? _offer;
    private readonly CancellationTokenSource _cts = new();
    private bool _busy;

    // offer: the new version already found (from the bar, a notice or the badge): its notes show at once.
    // Without one, the window checks when it opens. Nothing is installed until Install is clicked.
    public UpdateWindow(UpdateManifest? offer = null, bool checkNow = true)
    {
        InitializeComponent();
        VersionText.Text = $"You are using version {UpdateService.CurrentVersion}.";
        Loaded += (_, _) =>
        {
            if (UpdateService.PublicKey() == null)
                Say("This copy of the program has no update key, so it cannot check for updates.", true);
            else if (offer != null && UpdateRules.IsNewer(offer.Version, UpdateService.CurrentVersion))
                ShowOffer(offer);
            else if (checkNow)
                Check_Click(this, new RoutedEventArgs());
        };
        Closing += (_, e) => { if (_busy) e.Cancel = true; else _cts.Cancel(); };
    }

    private void Say(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = new SolidColorBrush(error ? Color.FromRgb(0xB4, 0x23, 0x18) : Color.FromRgb(0x10, 0x18, 0x28));
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        CheckButton.IsEnabled = !busy;
        InstallButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
     
    }

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        _offer = null;
        InstallButton.Visibility = Visibility.Collapsed;
        NotesBox.Visibility = Visibility.Collapsed;
        SetBusy(true);
        Say("Checking\u2026");
        try
        {
            var manifest = await UpdateService.CheckAsync(UpdateService.UpdateAddress, _cts.Token);
            if (!UpdateRules.IsNewer(manifest.Version, UpdateService.CurrentVersion))
            {
                Say($"You already have the newest version ({UpdateService.CurrentVersion}).");
                return;
            }

            ShowOffer(manifest);
        }
        catch (Exception ex) { Say(ex.Message, true); }
        finally { SetBusy(false); }
    }

    // The new version and its release notes. The Admin reads them, then clicks Install.
    private void ShowOffer(UpdateManifest manifest)
    {
        _offer = manifest;
        var isAdmin = Session.Role == "admin";
        Say($"Version {manifest.Version} is available" + (manifest.Released.Length > 0 ? $" (released {manifest.Released})" : "") +
            $". You have {UpdateService.CurrentVersion}." + (isAdmin ? "" : " Only the Admin can install it."));
        NotesBox.Text = string.IsNullOrWhiteSpace(manifest.Notes) ? "No notes were given for this version." : manifest.Notes;
        NotesBox.Visibility = Visibility.Visible;
        NotesBox.ScrollToHome();
        CheckButton.Visibility = Visibility.Collapsed;
        InstallButton.Content = $"Install version {manifest.Version}";
        InstallButton.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        InstallHint.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        if (isAdmin) InstallButton.Focus();
    }

    private async void Install_Click(object sender, RoutedEventArgs e) => await RunInstall();

    private async Task RunInstall()
    {
        if (_offer == null || Session.Role != "admin") return;
        var offer = _offer;
        InstallHint.Visibility = Visibility.Collapsed;      // the Install button was the confirmation (what it does is shown above it)

        SetBusy(true);
        Bar.Value = 0;
        Bar.Visibility = Visibility.Visible;
        PercentText.Text = "0%";
        PercentText.Visibility = Visibility.Visible;
        try
        {
            // 1. backup first (only where the data is: a PC connected to the server has no data of its own)
            var backup = "";
            if (Session.MasterKey != null)
            {
                Say("Making a backup of your data\u2026");
                var backupDir = Path.Combine(AppPaths.CompanyDir, "backups");
                Directory.CreateDirectory(backupDir);
                backup = Path.Combine(backupDir, $"before-update-{offer.Version}-{DateTime.Now:yyyyMMdd-HHmmss}.cqb");
                await Task.Run(() => new BackupService(AppPaths.DbFile, AppPaths.KeyFile, Session.KeyHex, Session.UserName).CreateBackup(backup));
            }

            // 2. download and check
            Say("Downloading the update\u2026");
            var folder = Directory.CreateTempSubdirectory("cheque-update-").FullName;
            var installer = Path.Combine(folder, $"ChequeSystem-Setup-{offer.Version}.exe");
            await UpdateService.DownloadAsync(offer, installer, new Progress<double>(p => { Bar.Value = p; PercentText.Text = $"{(int)(p * 100)}%"; }), _cts.Token);

            // 3. record it, then hand over to the installer
            Say("Starting the installer\u2026");
            using (var c = AppDb.Open())
                new AuditWriter(c).Write(Session.UserName, "UPDATE_STARTED",
                    $"from {UpdateService.CurrentVersion} to {offer.Version}; backup {(backup.Length == 0 ? "on the main PC" : Path.GetFileName(backup))}");

            Process.Start(new ProcessStartInfo(installer, "/SILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute = true });
            _busy = false;
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            Say("The update was not installed: " + ex.Message + "\nYour data and your current version are untouched.", true);
            Bar.Visibility = Visibility.Collapsed;
            PercentText.Visibility = Visibility.Collapsed;
            SetBusy(false);
        }
    }
}
