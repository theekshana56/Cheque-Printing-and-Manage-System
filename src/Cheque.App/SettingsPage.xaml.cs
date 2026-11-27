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

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        ShowServerCard();
        try
        {
            var (o, company) = await Task.Run(() =>
            {
                var s = new SettingsService(AppDb.Open, Session.UserName);
                return (s.LoadFlagOptions(), s.CompanyName());
            });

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

    // Main PC: share the data with the other PCs. Connected PC: shows the main PC and can disconnect.
    private void ShowServerCard()
    {
        if (ServerConnection.IsOn)
        {
            ServerText.Text = $"This company's data is on the main PC ({ServerConnection.ServerName}). Nothing of it is kept on this PC.";
            ServerButton.Content = "Disconnect this PC";
        }
        else
        {
            ServerText.Text = "Let the other office PCs work on the companies kept on this PC, like QuickBooks multi-user. This PC becomes the main PC.";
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

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TimeSpan.TryParseExact(StartBox.Text.Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var start) ||
            !TimeSpan.TryParseExact(EndBox.Text.Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var end))
        { Show("Type the times like 08:30.", true); return; }

        if (!Money.TryParseCents(LargeBox.Text, out var cents))
        { Show("The large amount limit is not a valid amount.", true); return; }

        if (!int.TryParse(VoidsBox.Text.Trim(), out var voids))
        { Show("Voids per day must be a whole number.", true); return; }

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
                if (!AppPaths.CompanyOnServer) CompanyStore.SetName(AppPaths.CompanyDir, company);   // "Open a company" shows it
            });
            Show("Saved.", false);
        }
        catch (ArgumentException ex)
        {
            Show(ex.Message, true);
        }
    }
}