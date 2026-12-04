using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class SettingsPage : UserControl
{
    public SettingsPage() { InitializeComponent(); }

    private (CheckBox Box, DayOfWeek Day)[] Days => new[]
    {
        (DayMon, DayOfWeek.Monday), (DayTue, DayOfWeek.Tuesday), (DayWed, DayOfWeek.Wednesday),
        (DayThu, DayOfWeek.Thursday), (DayFri, DayOfWeek.Friday), (DaySat, DayOfWeek.Saturday),
        (DaySun, DayOfWeek.Sunday)
    };

    // ===== Reading photos of handwritten cheques with AI =====

    private async Task LoadAiAsync()
    {
        try
        {
            var ai = AppDb.PhotoReading();
            var ((on, hasKey), (model, provider)) = await Task.Run(() => (ai.Load(), ai.Details()));
            AiCheck.IsChecked = on;
            AiModelBox.Text = model ?? "";
            AiKeyHint.Text = hasKey ? $"A key is saved{(provider != null ? $" ({provider})" : "")}. Leave the box empty to keep it, or paste a new one."
                                    : "No key saved yet.";
        }
        catch { AiKeyHint.Text = "Not available until the main PC is updated to this version."; }
    }

    // Checks the key typed in the box (or the saved one) with one tiny test picture
    private async void AiTest_Click(object sender, RoutedEventArgs e)
    {
        var typed = AiKeyBox.Password.Trim();
        var model = AiModelBox.Text;
        AiTestButton.IsEnabled = false;
        AiMessage.Foreground = (Brush)FindResource("TextSecondaryBrush");
        AiMessage.Text = "Testing… this takes a few seconds.";
        try
        {
            var key = typed.Length > 0 ? typed : await Task.Run(() => AppDb.PhotoReading().StoredKey());
            if (string.IsNullOrEmpty(key))
            {
                AiMessage.Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18));
                AiMessage.Text = "Paste an API key in the box first (or save one).";
                return;
            }
            var result = await ChequePhotoAi.TestAsync(key, model);
            AiMessage.Foreground = new SolidColorBrush(Color.FromRgb(0x02, 0x7A, 0x48));
            AiMessage.Text = "\u2713  " + result + (typed.Length > 0 ? " Click Save to keep this key." : "");
        }
        catch (Exception ex)
        {
            AiMessage.Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18));
            AiMessage.Text = "\u26A0  Not working: " + ex.Message;
        }
        finally { AiTestButton.IsEnabled = true; }
    }

    private async void AiSave_Click(object sender, RoutedEventArgs e)
    {
        AiMessage.Text = "";
        var on = AiCheck.IsChecked == true;
        var key = AiKeyBox.Password;
        var model = AiModelBox.Text;
        try
        {
            await Task.Run(() => AppDb.PhotoReading().Save(on, key, model));
            AiKeyBox.Clear();
            AiMessage.Foreground = new SolidColorBrush(Color.FromRgb(0x02, 0x7A, 0x48));
            AiMessage.Text = on ? "Saved. Cheque photos are read with AI." : "Saved. Cheque photos are read offline only.";
            await LoadAiAsync();
        }
        catch (Exception ex)
        {
            AiMessage.Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18));
            AiMessage.Text = ex.Message;
        }
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        ShowServerCard();
        _ = LoadAiAsync();
        _ = LoadAutoUpdateAsync();
        try
        {
            var (o, company, approval, autoDays) = await Task.Run(() =>
            {
                var s = new SettingsService(AppDb.Open, Session.UserName);
                return (s.LoadFlagOptions(), s.CompanyName(), s.ApprovalLimitCents(), s.AutoClearDays());
            });
            ApprovalBox.Text = approval == 0 ? "0" : Money.Format(approval);
            AutoClearCheck.IsChecked = autoDays > 0;
            AutoClearBox.Text = (autoDays > 0 ? autoDays : ChequeRules.DefaultAutoClearDays).ToString();
            AutoClear_Changed(this, new RoutedEventArgs());

            CompanyBox.Text = company;
            foreach (var (box, day) in Days) box.IsChecked = o.WorkDays.Contains(day);
            StartBox.Text = o.WorkStart.ToString(@"hh\:mm");
            EndBox.Text = o.WorkEnd.ToString(@"hh\:mm");
            LargeBox.Text = Money.Format(o.LargeAmountCents);
            VoidsBox.Text = o.VoidsPerDay.ToString();
        }
        catch (Exception ex)
        {
            Show("Could not load the settings: " + ex.Message, true);
        }
        await ShowEmailStatusAsync();
    }

    private async Task ShowEmailStatusAsync()
    {
        try
        {
            var s = await Task.Run(() => AppDb.Email().Load());
            var on = EmailKinds.Choosable.Count(s.IsOn);
            EmailStatus.Text = !s.Connected ? "Not set up yet."
                             : on == 0 ? $"Connected ({s.SenderText}). No emails are turned on."
                             : $"Connected ({s.SenderText}). {on} of {EmailKinds.Choosable.Length} kinds of email are on.";
            EmailStatus.Foreground = s.Connected && on > 0
                ? new SolidColorBrush(Color.FromRgb(0x06, 0x76, 0x47))
                : (Brush)FindResource("TextSecondaryBrush");
        }
        catch { EmailStatus.Text = ""; }
    }

    private async void Email_Click(object sender, RoutedEventArgs e)
    {
        new EmailSettingsWindow { Owner = Window.GetWindow(this) }.ShowDialog();
        await ShowEmailStatusAsync();
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        var w = new ChangePasswordWindow { Owner = Window.GetWindow(this) };
        if (w.ShowDialog() == true) Show("Password changed.", false);
    }

    // ===== "Update the main PC automatically" (Admin; shown on the main PC and on PCs connected to it) =====

    private async Task LoadAutoUpdateAsync()
    {
        try
        {
            if (Session.Role != "admin") return;
            bool? on = await Task.Run<bool?>(() =>
            {
                if (ServerConnection.IsOn) return ServerConnection.Client!.AutoUpdateOn();
                if (ServerSharing.Status() != ServerSharing.State.NotInstalled) return AutoUpdateSetting.IsOn(AppPaths.DataDir);
                return null;                       // this PC does not share: there is no main PC to update
            });
            if (on == null) return;
            AutoUpdateCheck.IsChecked = on;
            AutoUpdateCheck.Visibility = Visibility.Visible;
            AutoUpdateHint.Visibility = Visibility.Visible;
        }
        catch { /* an older main PC: it has no automatic updates yet */ }
    }

    private async void AutoUpdate_Click(object sender, RoutedEventArgs e)
    {
        var on = AutoUpdateCheck.IsChecked == true;
        AutoUpdateCheck.IsEnabled = false;
        try
        {
            await Task.Run(() =>
            {
                if (ServerConnection.IsOn) ServerConnection.Client!.SetAutoUpdate(on);
                else AutoUpdateSetting.Set(AppPaths.DataDir, on, Session.UserName);
                AppAudit.Write(on ? "AUTO_UPDATE_ON" : "AUTO_UPDATE_OFF");
            });
        }
        catch (Exception ex)
        {
            AutoUpdateCheck.IsChecked = !on;
            MessageBox.Show(Window.GetWindow(this), "Could not change it: " + ex.Message, "Program updates",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { AutoUpdateCheck.IsEnabled = true; }
    }

    // Main PC: share the data with the other PCs. Connected PC: shows the main PC and can disconnect.
    private void ShowServerCard()
    {
        if (ServerConnection.IsOn)
        {
            ServerText.Text = $"This company file is on the main PC ({ServerConnection.ServerName}). Nothing of it is kept on this PC.";
            ServerButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            ServerText.Text = "Let the other office PCs open this company file over the network, like QuickBooks multi-user. This PC becomes the main PC.";
            ServerButton.Content = "Share this database…";
        }
    }

    private void Server_Click(object sender, RoutedEventArgs e)
    {
        if (!ServerConnection.IsOn)
        {
            new ShareDatabaseWindow { Owner = Window.GetWindow(this) }.ShowDialog();
            return;
        }

        var answer = MessageBox.Show(Window.GetWindow(this),
            $"Disconnect this PC from {ServerConnection.ServerName}?\n\nThe data stays safe on the main PC. " +
            "The program closes. Companies kept on this PC are not affected.",
            "Disconnect", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        try { AppAudit.Write("PC_DISCONNECTED", Environment.MachineName); } catch { }
        try { System.IO.File.Delete(AppPaths.ServerLinkFile); }
        catch (Exception ex) { Show("Could not disconnect: " + ex.Message, true); return; }
        Application.Current.Shutdown();
    }

    private void Updates_Click(object sender, RoutedEventArgs e)
        => new UpdateWindow { Owner = Window.GetWindow(this) }.ShowDialog();

    private void Viewer_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            using (var c = AppDb.Open()) new AuditWriter(c).Write(Session.UserName, "DATABASE_VIEWED");
            new DatabaseViewerWindow { Owner = Window.GetWindow(this) }.ShowDialog();
        }
        catch (Exception ex) { Show("Could not open the viewer: " + ex.Message, true); }
    }

    private void Show(string text, bool error)
    {
        MessageText.Text = text;
        MessageText.Foreground = new SolidColorBrush(error ? Color.FromRgb(0xB4, 0x23, 0x18)
                                                           : Color.FromRgb(0x06, 0x76, 0x47));
    }

    private void AutoClear_Changed(object sender, RoutedEventArgs e)
        => AutoClearPanel.IsEnabled = AutoClearCheck.IsChecked == true;

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TimeSpan.TryParseExact(StartBox.Text.Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var start) ||
            !TimeSpan.TryParseExact(EndBox.Text.Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var end))
        { Show("Type the times like 08:30.", true); return; }

        if (!Money.TryParseCents(LargeBox.Text, out var cents))
        { Show("The large amount limit is not a valid amount.", true); return; }

        long approval = 0;
        var approvalText = ApprovalBox.Text.Trim();
        if (approvalText.Length > 0 && approvalText != "0" && !Money.TryParseCents(approvalText, out approval))
        { Show("The approval limit is not a valid amount (0 turns it off).", true); return; }

        if (!int.TryParse(VoidsBox.Text.Trim(), out var voids))
        { Show("Voids per day must be a whole number.", true); return; }

        var autoDays = 0;
        if (AutoClearCheck.IsChecked == true &&
            (!int.TryParse(AutoClearBox.Text.Trim(), out autoDays) || autoDays < 1 || autoDays > ChequeRules.MaxAutoClearDays))
        { Show($"The working days for automatic clearing must be from 1 to {ChequeRules.MaxAutoClearDays}.", true); return; }

        var options = new FlagOptions
        {
            WorkStart = start,
            WorkEnd = end,
            LargeAmountCents = cents,
            VoidsPerDay = voids,
            WorkDays = Days.Where(d => d.Box.IsChecked == true).Select(d => d.Day).ToHashSet()
        };
        var company = CompanyBox.Text;

        try
        {
            await Task.Run(() =>
            {
                var s = new SettingsService(AppDb.Open, Session.UserName);
                s.SaveFlagOptions(options);
                s.SaveCompanyName(company);
                if (s.ApprovalLimitCents() != approval) s.SaveApprovalLimit(approval);
                if (s.AutoClearDays() != autoDays) s.SaveAutoClearDays(autoDays);
            });
            Show("Saved.", false);
        }
        catch (ArgumentException ex)
        {
            Show(ex.Message, true);
        }
    }
}