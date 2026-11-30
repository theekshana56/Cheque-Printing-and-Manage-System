using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac.Views;

// Settings › Email (Admin only); the same settings as the Windows version
public partial class EmailSettingsWindow : Window
{
    private EmailSettings _settings = new();

    private (CheckBox Box, string Kind)[] Kinds => new[]
    {
        (KindAdvice, EmailKinds.PaymentAdvice), (KindReminder, EmailKinds.Reminder), (KindAlert, EmailKinds.Alert),
        (KindSummary, EmailKinds.DailySummary), (KindBackup, EmailKinds.Backup)
    };

    public EmailSettingsWindow()
    {
        InitializeComponent();
        ReminderDaysBox.ItemsSource = Enumerable.Range(1, 14).ToList();
        Opened += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _settings = await Task.Run(() => Db.Email().Load());
            Show(_settings);
            await ShowWhoAsync();
            await LoadOutboxAsync();
        }
        catch (Exception ex) { Say("Could not load the email settings: " + ex.Message, true); }
    }

    private void Show(EmailSettings s)
    {
        UseMicrosoft.IsChecked = s.Provider == EmailProviders.Microsoft;
        UseSmtp.IsChecked = s.Provider == EmailProviders.Smtp;
        ClientIdBox.Text = s.MicrosoftClientId ?? "";
        TenantBox.Text = s.MicrosoftTenant;
        HostBox.Text = s.SmtpHost ?? "";
        PortBox.Text = s.SmtpPort.ToString(CultureInfo.InvariantCulture);
        SslBox.IsChecked = s.SmtpSsl;
        SmtpUserBox.Text = s.SmtpUser ?? "";
        FromBox.Text = s.FromAddress ?? "";
        FromNameBox.Text = s.FromName;
        PasswordHint.Text = s.HasSmtpPassword ? "A password is saved (encrypted). Leave the box empty to keep it." : "Saved encrypted, inside the company file.";
        RecipientsBox.Text = string.Join(", ", s.Recipients);
        foreach (var (box, kind) in Kinds) box.IsChecked = s.IsOn(kind);
        SummaryTimeBox.Text = s.SummaryTime.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        ReminderDaysBox.SelectedItem = s.ReminderDays;
        ShowAccount();
        ShowPanels();
    }

    private async Task ShowWhoAsync()
    {
        try
        {
            var (with, without) = await Task.Run(() => EmailPeople.Coverage());
            ReminderWho.Text = (with.Count == 0 ? "No Admin or accountant has an email in their profile yet."
                                                : "Goes to: " + string.Join(", ", with) + ".") +
                               (without.Count == 0 ? "" : $"  No email in profile: {string.Join(", ", without)}. Add it in Users › Edit, or in My profile.");
        }
        catch { ReminderWho.Text = ""; }
    }

    private void ShowAccount()
    {
        var signedIn = !string.IsNullOrWhiteSpace(_settings.MicrosoftAccount);
        AccountTitle.Text = signedIn ? "Signed in as " + _settings.MicrosoftAccount : "Not signed in";
        AccountTitle.Foreground = new SolidColorBrush(Color.Parse(signedIn ? "#067647" : "#1D2939"));
        AccountText.Text = signedIn
            ? "Emails are sent from this mailbox and kept in its Sent Items."
            : "Sign in with the mailbox the emails should come from, for example accounts@yourcompany.lk.";
        SignInButton.Content = signedIn ? "Sign in again" : "Sign in with Microsoft";
        SignOutButton.IsVisible = signedIn;
    }

    private void Provider_Changed(object? sender, RoutedEventArgs e) => ShowPanels();

    private void ShowPanels()
    {
        if (MicrosoftPanel == null || SmtpPanel == null) return;
        MicrosoftPanel.IsVisible = UseMicrosoft.IsChecked == true;
        SmtpPanel.IsVisible = UseSmtp.IsChecked == true;
    }

    private EmailSettings? Read()
    {
        if (!int.TryParse((PortBox.Text ?? "").Trim(), out var port)) port = 587;
        if (!TimeSpan.TryParseExact((SummaryTimeBox.Text ?? "").Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var time) ||
            time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))
        {
            Say("Type the daily summary time like 18:00.", true);
            return null;
        }
        var (recipients, bad) = EmailRules.ParseList(RecipientsBox.Text);
        if (bad.Count > 0)
        {
            Say($"This does not look like an email address: {bad[0]}", true);
            return null;
        }
        var tenant = (TenantBox.Text ?? "").Trim();
        return new EmailSettings
        {
            Provider = UseSmtp.IsChecked == true ? EmailProviders.Smtp : EmailProviders.Microsoft,
            MicrosoftClientId = (ClientIdBox.Text ?? "").Trim(),
            MicrosoftTenant = tenant.Length == 0 ? "common" : tenant,
            MicrosoftAccount = _settings.MicrosoftAccount,
            SmtpHost = (HostBox.Text ?? "").Trim(),
            SmtpPort = port,
            SmtpSsl = SslBox.IsChecked == true,
            SmtpUser = (SmtpUserBox.Text ?? "").Trim(),
            HasSmtpPassword = _settings.HasSmtpPassword || (SmtpPasswordBox.Text ?? "").Length > 0,
            FromAddress = (FromBox.Text ?? "").Trim(),
            FromName = (FromNameBox.Text ?? "").Trim(),
            Recipients = recipients,
            Enabled = Kinds.Where(k => k.Box.IsChecked == true).Select(k => k.Kind).ToHashSet(),
            SummaryTime = time,
            ReminderDays = ReminderDaysBox.SelectedItem is int d ? d : 3
        };
    }

    private async Task<bool> SaveAsync()
    {
        var s = Read();
        if (s == null) return false;
        var password = (SmtpPasswordBox.Text ?? "").Length > 0 ? SmtpPasswordBox.Text : null;
        if (s.Enabled.Count > 0 && !s.Connected)
        {
            Say(s.Provider == EmailProviders.Microsoft
                ? "Sign in with Microsoft before turning emails on."
                : "Fill in the mail server and the send-from address before turning emails on.", true);
            return false;
        }
        try
        {
            await Task.Run(() => Db.Email().Save(s, password));
            SmtpPasswordBox.Text = "";
            _settings = await Task.Run(() => Db.Email().Load());
            Show(_settings);
            return true;
        }
        catch (ArgumentException ex) { Say(ex.Message, true); }
        catch (Exception ex) { Say("Could not save: " + ex.Message, true); }
        return false;
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (await SaveAsync()) Say("Saved. Emails are sent in the background while the program is open.", false);
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private async void SignIn_Click(object? sender, RoutedEventArgs e)
    {
        var s = Read();
        if (s == null) return;
        if (string.IsNullOrWhiteSpace(s.MicrosoftClientId))
        {
            Say("Enter the Application (client) ID first. It comes from the app registration in the Microsoft Entra admin center.", true);
            ClientIdBox.Focus();
            return;
        }

        SignInButton.IsEnabled = false;
        Say("Your web browser opens the Microsoft sign-in page. Sign in there, then come back here.", false);
        try
        {
            // The client ID and tenant are saved first, so the sign-in can be kept
            var saveFirst = new EmailSettings
            {
                Provider = EmailProviders.Microsoft,
                MicrosoftClientId = s.MicrosoftClientId,
                MicrosoftTenant = s.MicrosoftTenant,
                SmtpHost = _settings.SmtpHost, SmtpPort = _settings.SmtpPort, SmtpSsl = _settings.SmtpSsl,
                SmtpUser = _settings.SmtpUser, FromAddress = _settings.FromAddress, FromName = _settings.FromName,
                Recipients = _settings.Recipients, Enabled = _settings.Enabled, SummaryTime = _settings.SummaryTime,
                ReminderDays = _settings.ReminderDays
            };
            await Task.Run(() => Db.Email().Save(saveFirst));

            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var account = await MicrosoftMail.SignInAsync(s, cts.Token);
            await Task.Run(() => Db.Email().SetMicrosoftAccount(account));
            _settings = await Task.Run(() => Db.Email().Load());
            ShowAccount();
            UseMicrosoft.IsChecked = true;
            Say($"Signed in as {account}. Choose which emails to send, then click Save and \"Send test email\".", false);
            Activate();
        }
        catch (Microsoft.Identity.Client.MsalException ex) when (ex.ErrorCode == "authentication_canceled")
        {
            Say("The sign-in was cancelled.", true);
        }
        catch (OperationCanceledException) { Say("The sign-in took too long and was stopped. Please try again.", true); }
        catch (Exception ex) { Say("Could not sign in: " + ex.Message, true); }
        finally { SignInButton.IsEnabled = true; }
    }

    private async void SignOut_Click(object? sender, RoutedEventArgs e)
    {
        if (!await Dialogs.YesNo(this, "Sign out of Microsoft? No emails are sent until someone signs in again.", "Email")) return;
        try
        {
            try { await MicrosoftMail.SignOutAsync(_settings); } catch { /* the saved sign-in is removed below anyway */ }
            await Task.Run(() => Db.Email().SetMicrosoftAccount(null));
            _settings = await Task.Run(() => Db.Email().Load());
            ShowAccount();
            Say("Signed out.", false);
        }
        catch (Exception ex) { Say("Could not sign out: " + ex.Message, true); }
    }

    // Saves, then sends one email straight away (not through the outbox), so a problem shows here at once
    private async void Test_Click(object? sender, RoutedEventArgs e)
    {
        if (!await SaveAsync()) return;
        if (!_settings.Connected)
        {
            Say(_settings.Provider == EmailProviders.Microsoft ? "Sign in with Microsoft first." : "Fill in the mail server details first.", true);
            return;
        }
        var to = await Task.Run(() => Db.Email().OfficeRecipients());
        if (to.Count == 0 && _settings.Provider == EmailProviders.Microsoft && _settings.MicrosoftAccount != null)
            to = new List<string> { _settings.MicrosoftAccount };
        if (to.Count == 0) { Say("Enter at least one address under \"Who gets the office emails\".", true); return; }

        TestButton.IsEnabled = false;
        try
        {
            var company = await Task.Run(() => Db.Settings().CompanyName());
            var (subject, html) = EmailTemplates.Test(company.Length == 0 ? "Cheque System" : company, _settings.SenderText);
            await EmailSender.SendAsync(_settings, new EmailEnvelope(to, subject, html));
            await Task.Run(() => Db.Audit("EMAIL_TEST_SENT", "to " + string.Join(", ", to)));
            Say($"A test email was sent to {string.Join(", ", to)}. Check the inbox (and the junk folder the first time).", false);
        }
        catch (EmailSignInNeededException ex) { Say(ex.Message, true); }
        catch (Exception ex)
        {
            var inner = ex.InnerException?.Message;
            Say("The test email could not be sent: " + ex.Message + (inner == null ? "" : " (" + inner + ")"), true);
        }
        finally { TestButton.IsEnabled = true; }
    }

    // ===== Sent emails =====

    private async Task LoadOutboxAsync()
    {
        var rows = await Task.Run(() => Db.Email().Recent(100));
        OutboxGrid.ItemsSource = rows;
        OutboxEmpty.IsVisible = rows.Count == 0;
        OutboxGrid.IsVisible = rows.Count > 0;
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await LoadOutboxAsync();

    private async void Retry_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not OutboxRow row) return;
        await Task.Run(() => Db.Email().Retry(row.Id));
        await EmailSender.SendDueAsync();
        await LoadOutboxAsync();
    }

    private void Say(string text, bool error)
    {
        MessageText.Text = (error ? "⚠  " : "") + text;
        MessageText.Foreground = new SolidColorBrush(Color.Parse(error ? "#B42318" : "#067647"));
        MessageBanner.Background = new SolidColorBrush(Color.Parse(error ? "#FEF3F2" : "#ECFDF3"));
        MessageBanner.IsVisible = true;
        MessageBanner.BringIntoView();
    }
}
