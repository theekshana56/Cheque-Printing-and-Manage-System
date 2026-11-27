using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cheque.Data;
using Cheque.Security;

namespace Cheque.App;

public partial class FirstRunWindow : Window
{
    private int _step = 1;
    private bool _confirmed;
    private bool _completed;
    private bool _busy;
    private string _busyText = "";

    public FirstRunWindow()
    {
        InitializeComponent();
        ShowStep(1);
        Loaded += (_, _) => CompanyBox.Focus();
    }

    // Files that were already here when setup opened are never deleted by setup
    private readonly bool _keyWasThere = File.Exists(AppPaths.KeyFile);
    private readonly bool _dbWasThere = File.Exists(AppPaths.DbFile);

    // If the window is closed before setup finishes, leave nothing half-made behind
    protected override void OnClosed(EventArgs e)
    {
        if (!_completed) DeleteSetupFiles();
        base.OnClosed(e);
    }

    private void DeleteSetupFiles()
    {
        var made = new List<string>();
        if (!_keyWasThere) made.Add(AppPaths.KeyFile);
        if (!_dbWasThere)
        {
            made.Add(AppPaths.DbFile);
            made.AddRange(DbConnectionFactory.CompanionFiles(AppPaths.DbFile));
        }
        foreach (var f in made)
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
    }

    // ---------- showing the right step ----------

    private void ShowStep(int step)
    {
        _step = step;
        Step1Panel.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step2Panel.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step3Panel.Visibility = step == 3 ? Visibility.Visible : Visibility.Collapsed;

        PaintStep(Step1Dot, Step1Mark, Step1Title, 1, step);
        PaintStep(Step2Dot, Step2Mark, Step2Title, 2, step);
        PaintStep(Step3Dot, Step3Mark, Step3Title, 3, step);
        StepLabel.Text = $"STEP {step} OF 3";

        switch (step)
        {
            case 1:
                TitleText.Text = "Welcome";
                SubtitleText.Text = "Let's set up your Cheque System. It takes about two minutes.";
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

        BackButton.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (_busy) NextButton.Content = _busyText;
        UpdateNextEnabled();
    }

    // The list of steps on the left: done steps get a tick, the current one is white, later ones are faint
    private void PaintStep(Border dot, TextBlock mark, TextBlock title, int index, int current)
    {
        var accent = (Brush)FindResource("AccentBrush");
        var faint = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF));

        if (index <= current)
        {
            dot.Background = Brushes.White;
            dot.BorderBrush = Brushes.White;
            mark.Text = index < current ? "\u2713" : index.ToString();
            mark.Foreground = accent;
            title.Foreground = Brushes.White;
            title.FontWeight = index == current ? FontWeights.SemiBold : FontWeights.Normal;
        }
        else
        {
            dot.Background = Brushes.Transparent;
            dot.BorderBrush = faint;
            mark.Text = index.ToString();
            mark.Foreground = faint;
            title.Foreground = faint;
            title.FontWeight = FontWeights.Normal;
        }
    }

    // A rough guide to how hard a password is to guess, shown as a bar under the field
    private static void ShowStrength(string password, ProgressBar bar, TextBlock label)
    {
        var score = 0;
        if (password.Length >= 10) score++;
        if (password.Length >= 14) score++;
        if (password.Any(char.IsUpper) && password.Any(char.IsLower)) score++;
        if (password.Any(char.IsDigit) && password.Any(ch => !char.IsLetterOrDigit(ch))) score++;

        var (text, color) = password.Length == 0 ? ("", Color.FromRgb(0xD0, 0xD5, 0xDD))
            : password.Length < 10 ? ("Too short", Color.FromRgb(0xB4, 0x23, 0x18))
            : score <= 1 ? ("Weak", Color.FromRgb(0xB4, 0x23, 0x18))
            : score == 2 ? ("Fair", Color.FromRgb(0xDC, 0x68, 0x03))
            : score == 3 ? ("Good", Color.FromRgb(0x03, 0x98, 0x55))
            : ("Strong", Color.FromRgb(0x02, 0x7A, 0x48));

        bar.Value = password.Length == 0 ? 0 : Math.Max(1, score);
        bar.Foreground = new SolidColorBrush(color);
        label.Text = text;
        label.Foreground = new SolidColorBrush(color);
    }

    private void UpdateNextEnabled()
    {
        if (NextButton == null) return;
        if (_busy) { NextButton.IsEnabled = false; return; }

        NextButton.IsEnabled = _step switch
        {
            1 => CompanyBox.Text.Trim().Length > 0,
            2 => PasswordsValid(),
            _ => _confirmed
        };
    }

    private bool PasswordsValid()
    {
        var a = AdminPw.Password; var a2 = AdminPw2.Password;

        var longEnough = a.Length >= 10;
        var match = a.Length > 0 && a == a2;

        ShowStrength(a, AdminStrengthBar, AdminStrengthText);
        UiHelpers.SetRule(RuleLength, longEnough, "At least 10 characters");
        UiHelpers.SetRule(RuleMatch, match, "The repeated password matches");
        return longEnough && match;
    }

    private void Field_Changed(object? sender, EventArgs e) => UpdateNextEnabled();

    // ---------- busy state ----------

    private void SetBusy(bool busy, string text = "")
    {
        _busy = busy;
        _busyText = text;
        Mouse.OverrideCursor = busy ? Cursors.Wait : null;
        ContentArea.IsEnabled = !busy;
        BackButton.IsEnabled = !busy;
        if (busy) NextButton.Content = text;
        else ShowStep(_step);                 // restores button text and state
        if (busy) UpdateNextEnabled();
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void HideError() => ErrorBanner.Visibility = Visibility.Collapsed;

    // ---------- buttons ----------

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        HideError();
        if (_step == 2) ShowStep(1);
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        HideError();
        switch (_step)
        {
            case 1:
                ShowStep(2);
                AdminPw.FocusInput();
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
            var admin = AdminPw.Password;
            var recoveryKey = await Task.Run(() => KeyVault.Create(AppPaths.KeyFile, admin));

            KeyBox.Text = recoveryKey;
            ConfirmBox.Clear();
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
            var company = CompanyBox.Text.Trim();
            var admin = AdminPw.Password;

            await Task.Run(() =>
            {
                var master = KeyVault.UnlockWithPassword(AppPaths.KeyFile, "admin", admin)
                             ?? throw new InvalidOperationException("Could not unlock the new key file.");
                Session.Start("admin", KeyVault.AdminRole, master, "Admin");
                DatabaseSetup.Initialize(AppPaths.DbFile, Session.KeyHex, company);
                CompanyStore.SetName(AppPaths.CompanyDir, company);       // the name shown in "Open a company"
            });

            _completed = true;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Session.Clear();
            DeleteSetupFiles();
            _confirmed = false;
            _step = 1;
            ShowError("Setup failed: " + ex.Message + " Please start again.");
        }
        finally { SetBusy(false); }
    }

    // ---------- recovery key step ----------

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = "ChequeSystem-recovery-key.txt",
            Filter = "Text file|*.txt"
        };
        if (dlg.ShowDialog() == true)
            File.WriteAllText(dlg.FileName, KeyBox.Text + Environment.NewLine);
    }

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(KeyBox.Text); } catch { return; }
        CopyButton.Content = "Copied ✓";
        await Task.Delay(1500);
        CopyButton.Content = "Copy";
    }

    private void ConfirmBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ConfirmStatus == null) return;
        var text = ConfirmBox.Text.Trim();
        _confirmed = text.Length > 0 && KeyVault.VerifyRecoveryKey(AppPaths.KeyFile, text);

        UiHelpers.SetRule(ConfirmStatus, _confirmed,
            _confirmed ? "Key confirmed. You are ready to finish."
                       : "Open the file you saved and paste the key here.");
        UpdateNextEnabled();
    }

    private void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Cheque System backup (*.cqb)|*.cqb" };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var info = BackupService.Inspect(dialog.FileName);
            var answer = MessageBox.Show(this,
                $"Restore the backup made on {info.CreatedText} ({info.LogEntries} log entries)?\n\n" +
                "Afterwards, sign in with the passwords that were in use when the backup was made.",
                "Restore a backup", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;

            BackupService.Restore(dialog.FileName, AppPaths.CompanyDir);
            RestoreNote.Write($"Restored \"{Path.GetFileName(dialog.FileName)}\" made {info.CreatedText} " +
                              $"({info.LogEntries} log entries) on a new setup.");

            _completed = true;          // keep the restored files; do not clean up
            MessageBox.Show(this, "The backup was restored. Choose the company in the list (it is called \"New company\" until you sign in) and sign in.",
                            "Cheque System", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = false;
        }
        catch (InvalidDataException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not restore: " + ex.Message); }
    }
}