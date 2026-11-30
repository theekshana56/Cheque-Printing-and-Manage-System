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
        AttachedToVisualTree += async (_, _) =>
        {
            await LoadAsync();
            await ShowEmailStatusAsync();
        };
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
            var (o, company) = await Task.Run(() =>
            {
                var s = Db.Settings();
                return (s.LoadFlagOptions(), s.CompanyName());
            });
            CompanyBox.Text = company;
            foreach (var (box, day) in Days) box.IsChecked = o.WorkDays.Contains(day);
            StartBox.Text = o.WorkStart.ToString(@"hh\:mm");
            EndBox.Text = o.WorkEnd.ToString(@"hh\:mm");
            LargeBox.Text = Money.Format(o.LargeAmountCents);
            VoidsBox.Text = o.VoidsPerDay.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex) { Show("Could not load the settings: " + ex.Message, true); }
    }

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
            });
            Show("Saved.", false);
        }
        catch (ArgumentException ex) { Show(ex.Message, true); }
        catch (Exception ex) { Show("Could not save: " + ex.Message, true); }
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
