using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Core;

namespace Cheque.Mac.Views;

// Payment reminders and system notices (the same list as on Windows)
public partial class NotificationsView : UserControl
{
    public NotificationsView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => _ = LoadAsync();
    }

    private MainWindow? Main => TopLevel.GetTopLevel(this) as MainWindow;

    private void Filter_Changed(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true }) _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var unread = ShowUnread.IsChecked == true;
        var kind = ShowPayments.IsChecked == true ? NotificationKinds.Payment
                 : ShowSystem.IsChecked == true ? NotificationKinds.System
                 : null;
        try
        {
            var (list, count) = await Task.Run(() =>
            {
                var svc = Db.Notifications();
                return (svc.List(unread, kind), svc.UnreadCount());
            });
            NoteList.ItemsSource = list;
            EmptyText.IsVisible = list.Count == 0;
            EmptyText.Text = unread || count == 0 ? "You're all caught up." : "Nothing here yet.";
            SubtitleText.Text = count == 0
                ? "Payment reminders and notices, newest first."
                : $"{count} new  ·  payment reminders and notices, newest first.";
            ReadAllButton.IsEnabled = count > 0;
            Main?.RefreshNotifications();
        }
        catch (Exception ex) { SubtitleText.Text = "Could not load the notifications: " + ex.Message; }
    }

    private static void MarkRead(NotificationItem n)
    {
        if (n.IsRead) return;
        try { Db.Notifications().MarkRead(n.Id); }
        catch { /* only a mark */ }
    }

    private void Read_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not NotificationItem n) return;
        MarkRead(n);
        _ = LoadAsync();
    }

    private void Action_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not NotificationItem n) return;
        MarkRead(n);
        Main?.RefreshNotifications();
        if (n.ChequeId is long chequeId) Main?.OpenCheque(chequeId);          // returned, stale, needs approval
        else if (n.Kind == NotificationKinds.Payment) Main?.ShowPage("calendar");
        else if (n.Key.StartsWith("backup|", StringComparison.Ordinal)) Main?.ShowPage("backup");
        else _ = LoadAsync();
    }

    private void ReadAll_Click(object? sender, RoutedEventArgs e)
    {
        try { Db.Notifications().MarkAllRead(); }
        catch { /* shown again on the next load */ }
        _ = LoadAsync();
    }
}
