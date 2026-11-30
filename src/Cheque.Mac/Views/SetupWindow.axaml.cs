using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Cheque.Data;
using Cheque.Security;

namespace Cheque.Mac.Views;

// Setting up a new company file: company name, Admin password, recovery key (the same steps as on Windows)
public partial class SetupWindow : Window
{
    private int _step = 1;
    private bool _confirmed;
    private bool _completed;
    private bool _busy;

    // Files that were already there when setup opened are never deleted by setup
    private readonly bool _keyWasThere = File.Exists(MacPaths.KeyFile);
    private readonly bool _dbWasThere = File.Exists(MacPaths.DbFile);

    // True when setup finished and the Admin is signed in
    public bool Ok { get; private set; }

    public SetupWindow() : this("") { }

    public SetupWindow(string companyName)
    {
        InitializeComponent();
        CompanyBox.Text = companyName;
        ShowStep(1);
        Opened += (_, _) => CompanyBox.Focus();
    }

    // Closed before setup finished: leave nothing half-made behind
    protected override void OnClosed(EventArgs e)
    {
        if (!_completed) DeleteSetupFiles();
        base.OnClosed(e);
    }

    private void DeleteSetupFiles()
    {
        var made = new List<string>();
        if (!_keyWasThere) made.Add(MacPaths.KeyFile);
        if (!_dbWasThere)
        {
            made.Add(MacPaths.DbFile);
            made.AddRange(DbConnectionFactory.CompanionFiles(MacPaths.DbFile));
        }
        foreach (var f in made)
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
    }

    private void ShowStep(int step)
    {
        _step = step;
        Step1Panel.IsVisible = step == 1;
        Step2Panel.IsVisible = step == 2;
        Step3Panel.IsVisible = step == 3;
        StepLabel.Text = $"STEP {step} OF 3";
        foreach (var (title, index) in new[] { (Step1Title, 1), (Step2Title, 2), (Step3Title, 3) })
        {
            title.Opacity = index <= step ? 1 : 0.55;
            title.FontWeight = index == step ? FontWeight.SemiBold : FontWeight.Normal;
        }

        switch (step)
        {
            case 1:
                TitleText.Text = "Welcome";
                SubtitleText.Text = "Let's set up your company. It takes about two minutes.";
                NextButton.Content = "Continue";
                break;
            case 2:
                TitleText.Text = "Create the Admin password";
                SubtitleText.Text = "The Admin sets up the system and adds the accountants afterwards.";
                NextButton.Content = "Continue";
                break;
            default:
                TitleText.Text = "Save your recovery key";
                SubtitleText.Text = "Do this now. It is shown only once.";
                NextButton.Content = "Finish setup";
                ConfirmStatus.Text = "Open the file you saved and paste the key here.";
                break;
        }
        BackButton.IsVisible = step == 2;
        UpdateNext();
    }

    private void UpdateNext()
    {
        if (_busy) { NextButton.IsEnabled = false; return; }
        NextButton.IsEnabled = _step switch
        {
            1 => (CompanyBox.Text ?? "").Trim().Length > 0,
            2 => PasswordsValid(),
            _ => _confirmed
        };
    }

    // A rough guide to how hard the password is to guess, and the two rules
    private bool PasswordsValid()
    {
        var a = AdminPw.Text ?? "";
        var a2 = AdminPw2.Text ?? "";
        var longEnough = a.Length >= 10;
        var match = a.Length > 0 && a == a2;

        var score = 0;
        if (a.Length >= 10) score++;
        if (a.Length >= 14) score++;
        if (a.Any(char.IsUpper) && a.Any(char.IsLower)) score++;
        if (a.Any(char.IsDigit) && a.Any(ch => !char.IsLetterOrDigit(ch))) score++;
        var (text, color) = a.Length == 0 ? ("", "#D0D5DD")
            : a.Length < 10 ? ("Too short", "#B42318")
            : score <= 1 ? ("Weak", "#B42318")
            : score == 2 ? ("Fair", "#DC6803")
            : score == 3 ? ("Good", "#039855")
            : ("Strong", "#027A48");
        StrengthBar.Value = a.Length == 0 ? 0 : Math.Max(1, score);
        StrengthBar.Foreground = Brush.Parse(color);
        StrengthText.Text = text;
        StrengthText.Foreground = Brush.Parse(color);

        SetRule(RuleLength, longEnough, "At least 10 characters");
        SetRule(RuleMatch, match, "The repeated password matches");
        return longEnough && match;
    }

    private static void SetRule(TextBlock rule, bool ok, string text)
    {
        rule.Text = (ok ? "✓  " : "○  ") + text;
        rule.Foreground = Brush.Parse(ok ? "#027A48" : "#667085");
    }

    private void Field_Changed(object? sender, TextChangedEventArgs e) => UpdateNext();

    private void SetBusy(bool busy, string text = "")
    {
        _busy = busy;
        Cursor = busy ? new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Wait) : null;
        Step1Panel.IsEnabled = Step2Panel.IsEnabled = Step3Panel.IsEnabled = BackButton.IsEnabled = !busy;
        if (busy) NextButton.Content = text; else ShowStep(_step);
        UpdateNext();
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void HideError() => ErrorBanner.IsVisible = false;

    private void Back_Click(object? sender, RoutedEventArgs e)
    {
        HideError();
        if (_step == 2) ShowStep(1);
    }

    private async void Next_Click(object? sender, RoutedEventArgs e)
    {
        HideError();
        if (!NextButton.IsEnabled) return;
        switch (_step)
        {
            case 1:
                ShowStep(2);
                AdminPw.Focus();
                break;
            case 2:
                await CreateKeysAsync();
                break;
            default:
                await FinishAsync();
                break;
        }
    }

    private async Task CreateKeysAsync()
    {
        SetBusy(true, "Creating secure keys…");
        try
        {
            var admin = AdminPw.Text ?? "";
            var keyFile = MacPaths.KeyFile;
            var recoveryKey = await Task.Run(() => KeyVault.Create(keyFile, admin));
            KeyBox.Text = recoveryKey;
            ConfirmBox.Text = "";
            _confirmed = false;
            _step = 3;
        }
        catch (Exception ex)
        {
            DeleteSetupFiles();
            ShowError("Could not create the keys: " + ex.Message);
        }
        finally { SetBusy(false); }
    }

    private async Task FinishAsync()
    {
        SetBusy(true, "Setting up…");
        try
        {
            var company = (CompanyBox.Text ?? "").Trim();
            var admin = AdminPw.Text ?? "";
            var keyFile = MacPaths.KeyFile;
            var dbFile = MacPaths.DbFile;
            Directory.CreateDirectory(Path.GetDirectoryName(dbFile)!);

            await Task.Run(() =>
            {
                var master = KeyVault.UnlockWithPassword(keyFile, "admin", admin)
                             ?? throw new InvalidOperationException("Could not unlock the new key file.");
                Session.Start("admin", KeyVault.AdminRole, master, "Admin");
                DatabaseSetup.Initialize(dbFile, Session.KeyHex, company);
            });

            _completed = true;
            Ok = true;
            Close();
        }
        catch (Exception ex)
        {
            Session.Clear();
            DeleteSetupFiles();
            _confirmed = false;
            _step = 1;
            ShowError("Setup failed: " + ex.Message + " Please start again.");
        }
        finally { if (!Ok) SetBusy(false); }
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the recovery key",
            SuggestedFileName = "ChequeSystem-recovery-key.txt",
            DefaultExtension = "txt"
        });
        var path = file?.TryGetLocalPath();
        if (path != null) await File.WriteAllTextAsync(path, KeyBox.Text + Environment.NewLine);
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;
        await clipboard.SetTextAsync(KeyBox.Text ?? "");
        CopyButton.Content = "Copied ✓";
        await Task.Delay(1500);
        CopyButton.Content = "Copy";
    }

    private void Confirm_Changed(object? sender, TextChangedEventArgs e)
    {
        var text = (ConfirmBox.Text ?? "").Trim();
        _confirmed = text.Length > 0 && File.Exists(MacPaths.KeyFile) && KeyVault.VerifyRecoveryKey(MacPaths.KeyFile, text);
        SetRule(ConfirmStatus, _confirmed, _confirmed ? "Key confirmed. You are ready to finish."
                                                      : "Open the file you saved and paste the key here.");
        UpdateNext();
    }

    // Moving from another computer: put a backup into this new company file instead of a new setup
    private async void RestoreBackup_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a Cheque System backup",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Cheque System backup") { Patterns = new[] { "*.cqb" } } }
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;

        try
        {
            var info = BackupService.Inspect(path);
            if (!await Dialogs.YesNo(this,
                    $"Restore the backup made on {info.CreatedText} ({info.LogEntries} log entries)?\n\n" +
                    "Afterwards, sign in with the passwords that were in use when the backup was made.",
                    "Restore a backup")) return;

            Directory.CreateDirectory(Path.GetDirectoryName(MacPaths.DbFile)!);
            BackupService.Restore(path, MacPaths.DbFile, MacPaths.KeyFile);
            RestoreNote.Write($"Restored \"{Path.GetFileName(path)}\" made {info.CreatedText} ({info.LogEntries} log entries) on a new setup.");
            _completed = true;            // keep the restored files
            await Dialogs.Info(this, "The backup was restored into this company file. Open it and sign in.");
            Close();
        }
        catch (InvalidDataException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not restore: " + ex.Message); }
    }
}
