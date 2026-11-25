using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class HomePage : UserControl
{
    public HomePage() { InitializeComponent(); }

    private static string Greeting()
    {
        var hour = DateTime.Now.Hour;
        return hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        var isAdmin = Session.Role == "admin";
        GreetingText.Text = $"{Greeting()}, {(isAdmin ? "Admin" : "Accountant")}";
        AdminTiles.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        RecentCard.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;

        try
        {
            var data = await Task.Run(() => new DashboardService(AppDb.Open, Session.UserName).Load(isAdmin));

            DraftsNumber.Text = data.DraftsWaiting.ToString();
            PrintedNumber.Text = data.PrintedToday.ToString();
            PrintedSub.Text = $"{Money.Currency} {Money.Format(data.PrintedTodayCents)}";
            VoidedNumber.Text = data.VoidedToday.ToString();

            var notes = data.Alerts.ToList();
            if (data.BackupReminder != null) notes.Add(data.BackupReminder);
            if (notes.Count > 0)
            {
                AlertText.Text = string.Join("\n", notes.Select(a => "•  " + a));
                AlertBox.Visibility = Visibility.Visible;
            }

            if (!isAdmin) return;

            AttentionNumber.Text = data.NeedAttentionToday.ToString();
            if (data.NeedAttentionToday > 0)
                AttentionNumber.Foreground = new SolidColorBrush(Color.FromRgb(0xB5, 0x47, 0x08));
            else
                AttentionNumber.ClearValue(TextBlock.ForegroundProperty);

            if (data.LogOk)
            {
                LogStatusText.Text = "✓  Verified";
                LogStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x06, 0x76, 0x47));
            }
            else
            {
                LogStatusText.Text = $"⚠  Altered at entry #{data.LogBrokenAt}";
                LogStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18));
            }

            RecentList.ItemsSource = data.Recent;
            EmptyRecent.Visibility = data.Recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not load the dashboard: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}