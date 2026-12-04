using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Cheque.Core;
using Cheque.Security;

namespace Cheque.Mac.Views;

// The Admin's settings (the same values as the Windows Settings page)
public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        if (ServerConnection.IsOn)
        {
            ShareText.Text = $"This company is kept on the main PC ({ServerConnection.ServerName}). Sharing is set up there.";
            ShareButton.IsVisible = false;
        }
        VersionText.Text = $"This is version {MacUpdates.CurrentVersion} for {(MacUpdates.Arch == "arm64" ? "Macs with an Apple chip" : "Intel Macs")}.";
        AttachedToVisualTree += async (_, _) =>
        {
            await LoadAsync();
            await ShowEmailStatusAsync();
            await LoadAutoUpdateAsync();
            await LoadAiAsync();
        };
    }

    // ===== Reading photos of handwritten cheques with AI =====

    private async Task LoadAiAsync()
    {
        try
        {
            var ai = Db.PhotoReading();
            var ((on, hasKey), (model, provider)) = await Task.Run(() => (ai.Load(), ai.Details()));
            AiCheck.IsChecked = on;
            AiModelBox.Text = model ?? "";
            AiKeyHint.Text = hasKey ? $"A key is saved{(provider != null ? $" ({provider})" : "")}. Leave the box empty to keep it, or paste a new one."
                                    : "No key saved yet.";
        }
        catch { AiKeyHint.Text = "Not available until the main PC is updated to this version."; }
    }

    // Checks the key typed in the box (or the saved one) with one tiny test picture
    private async void AiTest_Click(object? sender, RoutedEventArgs e)
    {
        var typed = (AiKeyBox.Text ?? "").Trim();
        var model = AiModelBox.Text;
        AiTestButton.IsEnabled = false;
        AiMessage.Foreground = new SolidColorBrush(Color.Parse("#667085"));
        AiMessage.Text = "Testing… this takes a few seconds.";
        try
        {
            var key = typed.Length > 0 ? typed : await Task.Run(() => Db.PhotoReading().StoredKey());
            if (string.IsNullOrEmpty(key))
            {
                AiMessage.Foreground = new SolidColorBrush(Color.Parse("#B42318"));
                AiMessage.Text = "Paste an API key in the box first (or save one).";
                return;
            }
            var result = await Cheque.Data.ChequePhotoAi.TestAsync(key, model);
            AiMessage.Foreground = new SolidColorBrush(Color.Parse("#027A48"));
            AiMessage.Text = "\u2713  " + result + (typed.Length > 0 ? " Click Save to keep this key." : "");
        }
        catch (Exception ex)
        {
            AiMessage.Foreground = new SolidColorBrush(Color.Parse("#B42318"));
            AiMessage.Text = "\u26A0  Not working: " + ex.Message;
        }
        finally { AiTestButton.IsEnabled = true; }
    }

    private async void AiSave_Click(object? sender, RoutedEventArgs e)
    {
        AiMessage.Text = "";
        var on = AiCheck.IsChecked == true;
        var key = AiKeyBox.Text;
        var model = AiModelBox.Text;
        try
        {
            await Task.Run(() => Db.PhotoReading().Save(on, key, model));
            AiKeyBox.Text = "";
            AiMessage.Foreground = new SolidColorBrush(Color.Parse("#027A48"));
            AiMessage.Text = on ? "Saved. Cheque photos are read with AI." : "Saved. Cheque photos are not sent online.";
            await LoadAiAsync();
        }
        catch (Exception ex)
        {
            AiMessage.Foreground = new SolidColorBrush(Color.Parse("#B42318"));
            AiMessage.Text = ex.Message;
        }
    }

    // "Update the main PC automatically": the Admin, on a company kept on the main PC
    private async Task LoadAutoUpdateAsync()
    {
        if (!Session.IsAdmin || !ServerConnection.IsOn) return;
        try
        {
            var on = await Task.Run(() => ServerConnection.Client!.AutoUpdateOn());
            AutoUpdateCheck.IsChecked = on;
            AutoUpdateCheck.IsVisible = AutoUpdateHint.IsVisible = true;
        }
        catch { /* an older main PC: it has no automatic updates yet */ }
    }

    private async void AutoUpdate_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var on = AutoUpdateCheck.IsChecked == true;
        AutoUpdateCheck.IsEnabled = false;
        try
        {
            await Task.Run(() =>
            {
                ServerConnection.Client!.SetAutoUpdate(on);
                Db.Audit(on ? "AUTO_UPDATE_ON" : "AUTO_UPDATE_OFF");
            });
        }
        catch (Exception ex)
        {
            AutoUpdateCheck.IsChecked = !on;
            ShowUpdate("Could not change it: " + ex.Message, true);
        }
        finally { AutoUpdateCheck.IsEnabled = true; }
    }

    private async Task ShowEmailStatusAsync()
    {
        try
        {
            var s = await Task.Run(() => Db.Email().Load());
            var on = EmailKinds.Choosable.Count(s.IsOn);
            EmailStatus.Text = !s.Connected ? "Not set up yet."
                             : on == 0 ? $"Connected ({s.SenderText}). No emails are turned on."
                             : $"Connected ({s.SenderText}). {on} of {EmailKinds.Choosable.Length} kinds of email are on.";
        }
        catch { EmailStatus.Text = ""; }
    }

    private async void Share_Click(object? sender, RoutedEventArgs e) => await new ShareDatabaseWindow().ShowDialog(Owner);

    private async void Email_Click(object? sender, RoutedEventArgs e)
    {
        await new EmailSettingsWindow().ShowDialog(Owner);
        await ShowEmailStatusAsync();
    }

    private Window Owner => TopLevel.GetTopLevel(this) as Window ?? throw new InvalidOperationException("No window.");

    private (CheckBox Box, DayOfWeek Day)[] Days => new[]
    {
        (DayMon, DayOfWeek.Monday), (DayTue, DayOfWeek.Tuesday), (DayWed, DayOfWeek.Wednesday),
        (DayThu, DayOfWeek.Thursday), (DayFri, DayOfWeek.Friday), (DaySat, DayOfWeek.Saturday), (DaySun, DayOfWeek.Sunday)
    };

    private async Task LoadAsync()
    {
        try
        {
            var (o, company, approval, autoDays) = await Task.Run(() =>
            {
                var s = Db.Settings();
                return (s.LoadFlagOptions(), s.CompanyName(), s.ApprovalLimitCents(), s.AutoClearDays());
            });
            _autoDays = autoDays;
            AutoClearCheck.IsChecked = autoDays > 0;
            AutoClearBox.Text = (autoDays > 0 ? autoDays : ChequeRules.DefaultAutoClearDays).ToString();
            AutoClearPanel.IsEnabled = autoDays > 0;
            CompanyBox.Text = company;
            _approval = approval;
            ApprovalBox.Text = approval > 0 ? Money.Format(approval) : "";
            foreach (var (box, day) in Days) box.IsChecked = o.WorkDays.Contains(day);
            StartBox.Text = o.WorkStart.ToString(@"hh\:mm");
            EndBox.Text = o.WorkEnd.ToString(@"hh\:mm");
            LargeBox.Text = Money.Format(o.LargeAmountCents);
            VoidsBox.Text = o.VoidsPerDay.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex) { Show("Could not load the settings: " + ex.Message, true); }
    }

    private long _approval;
    private int _autoDays;

    private void AutoClear_Changed(object? sender, RoutedEventArgs e) => AutoClearPanel.IsEnabled = AutoClearCheck.IsChecked == true;

    private void Show(string text, bool error)
    {
        MessageText.Text = text;
        MessageText.Foreground = new SolidColorBrush(Color.Parse(error ? "#B42318" : "#067647"));
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (!TimeSpan.TryParseExact((StartBox.Text ?? "").Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var start) ||
            !TimeSpan.TryParseExact((EndBox.Text ?? "").Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var end))
        { Show("Type the times like 08:30.", true); return; }
        if (!Money.TryParseCents(LargeBox.Text, out var cents)) { Show("The large amount limit is not a valid amount.", true); return; }
        if (!int.TryParse((VoidsBox.Text ?? "").Trim(), out var voids)) { Show("Voids per day must be a whole number.", true); return; }
        var approvalText = (ApprovalBox.Text ?? "").Trim();
        long approval = 0;
        if (approvalText.Length > 0 && approvalText.Trim('0', '.', ',').Length > 0 && !Money.TryParseCents(approvalText, out approval))
        { Show("The approval limit is not a valid amount.", true); return; }
        var autoDays = 0;
        if (AutoClearCheck.IsChecked == true &&
            (!int.TryParse((AutoClearBox.Text ?? "").Trim(), out autoDays) || autoDays < 1 || autoDays > ChequeRules.MaxAutoClearDays))
        { Show($"The working days for automatic clearing must be from 1 to {ChequeRules.MaxAutoClearDays}.", true); return; }

        var options = new FlagOptions
        {
            WorkStart = start,
            WorkEnd = end,
            LargeAmountCents = cents,
            VoidsPerDay = voids,
            WorkDays = Days.Where(d => d.Box.IsChecked == true).Select(d => d.Day).ToHashSet()
        };
        var company = CompanyBox.Text ?? "";
        try
        {
            await Task.Run(() =>
            {
                var s = Db.Settings();
                s.SaveFlagOptions(options);
                s.SaveCompanyName(company);
                if (approval != _approval) s.SaveApprovalLimit(approval);    // only a real change is logged
                if (autoDays != _autoDays) s.SaveAutoClearDays(autoDays);
            });
            _approval = approval;
            _autoDays = autoDays;
            Show("Saved.", false);
        }
        catch (ArgumentException ex) { Show(ex.Message, true); }
        catch (Exception ex) { Show("Could not save: " + ex.Message, true); }
    }

    private UpdateManifest? _update;

    private void ShowUpdate(string text, bool error)
    {
        UpdateText.Text = text;
        UpdateText.Foreground = new SolidColorBrush(Color.Parse(error ? "#B42318" : "#344054"));
    }

    private async void CheckUpdate_Click(object? sender, RoutedEventArgs e)
    {
        CheckButton.IsEnabled = false;
        InstallButton.IsVisible = false;
        _update = null;
        ShowUpdate("Checking…", false);
        try
        {
            var m = await MacUpdates.CheckAsync(CancellationToken.None);
            if (MacUpdates.IsNewer(m))
            {
                _update = m;
                var notes = string.IsNullOrWhiteSpace(m.Notes) ? "" : "\n\n" + m.Notes;
                ShowUpdate($"Version {m.Version} is ready (released {m.Released}).{notes}", false);
                InstallButton.IsVisible = true;
            }
            else ShowUpdate($"You have the newest version ({MacUpdates.CurrentVersion}).", false);
        }
        catch (Exception ex) { ShowUpdate(ex.Message, true); }
        finally { CheckButton.IsEnabled = true; }
    }

    private async void InstallUpdate_Click(object? sender, RoutedEventArgs e)
    {
        if (_update is not { } m) return;
        CheckButton.IsEnabled = InstallButton.IsEnabled = false;
        UpdateProgress.Value = 0;
        UpdateProgress.IsVisible = true;
        ShowUpdate($"Downloading version {m.Version}…", false);
        try
        {
            var path = await MacUpdates.DownloadAsync(m, new Progress<double>(v => UpdateProgress.Value = v), CancellationToken.None);
            try { await Task.Run(() => Db.Audit("Update downloaded", $"Version {m.Version} for the Mac")); } catch { }
            MacUpdates.OpenDmg(path);
            ShowUpdate("The update is open in Finder. Quit Cheque System, drag Cheque System onto Applications and choose Replace, " +
                       "then open it again. Your companies and settings are kept.", false);
        }
        catch (Exception ex) { ShowUpdate(ex.Message, true); }
        finally
        {
            UpdateProgress.IsVisible = false;
            CheckButton.IsEnabled = InstallButton.IsEnabled = true;
        }
    }

    private async void Profile_Click(object? sender, RoutedEventArgs e)
    {
        if (Accounts.Find(Session.UserName) is { } me)
            await new ProfileWindow(me).ShowDialog(Owner);
    }

    private async void ChangePassword_Click(object? sender, RoutedEventArgs e)
    {
        var w = new ChangePasswordWindow();
        await w.ShowDialog(Owner);
        if (w.Changed) Show("Password changed.", false);
    }
}
