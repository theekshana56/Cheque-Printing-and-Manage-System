using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;

namespace Cheque.App;

public partial class NotificationsPage : UserControl
{
    public NotificationsPage() { InitializeComponent(); }

    private MainWindow? Main => Window.GetWindow(this) as MainWindow;

    private void Page_Loaded(object sender, RoutedEventArgs e) => _ = LoadAsync();

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var unread = ShowUnread.IsChecked == true;
        var kind = ShowPayments.IsChecked == true ? NotificationKinds.Payment
                 : ShowUpdates.IsChecked == true ? NotificationKinds.Update
                 : null;
        try
        {
            var (list, count, all) = await Task.Run(() =>
            {
                var svc = AppDb.Notifications();
                return (svc.List(unread, kind), svc.UnreadCount(), svc.List());
            });

            // How many each filter holds
            AllCount.Text = all.Count.ToString();
            UnreadCount.Text = all.Count(n => !n.IsRead).ToString();
            PaymentCount.Text = all.Count(n => n.Kind == NotificationKinds.Payment).ToString();
            UpdateCount.Text = all.Count(n => n.Kind == NotificationKinds.Update).ToString();

            NoteList.ItemsSource = list;
            EmptyPanel.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = unread || count == 0 ? "You're all caught up." : "Nothing here yet.";
            SubtitleText.Text = count == 0
                ? "Payment reminders and new versions of the program, newest first."
                : $"{count} new  ·  payment reminders and new versions of the program, newest first.";
            ReadAllButton.IsEnabled = count > 0;
            Main?.RefreshNotifications();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not load the notifications: " + ex.Message, "Cheque System",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void MarkRead(NotificationItem n)
    {
        if (n.IsRead) return;
        try { AppDb.Notifications().MarkRead(n.Id); }
        catch { /* only a mark */ }
    }

    private void Read_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not NotificationItem n) return;
        MarkRead(n);
        _ = LoadAsync();
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not NotificationItem n) return;
        MarkRead(n);
        Main?.RefreshNotifications();

        if (n.ChequeId is long chequeId) Main?.GoTo("cheques", request: new FindRequest("open", chequeId));
        else if (n.Kind == NotificationKinds.Payment) Main?.GoTo("calendar");
        else if (n.Kind == NotificationKinds.Update) Main?.OpenUpdate();
        _ = LoadAsync();
    }

    private void ReadAll_Click(object sender, RoutedEventArgs e)
    {
        try { AppDb.Notifications().MarkAllRead(); }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        _ = LoadAsync();
    }
}
