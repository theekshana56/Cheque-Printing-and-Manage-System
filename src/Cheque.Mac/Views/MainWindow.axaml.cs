using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Cheque.Security;

namespace Cheque.Mac.Views;

public partial class MainWindow : Window
{
    // True when the person signed out (the sign-in window comes back); false when the window was closed (quit)
    public bool SignedOut { get; private set; }

    // A backup was restored: the program closes, and is opened again to sign in
    public bool Restored { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        Title = $"{MacPaths.CompanyName} - Cheque System";
        CompanyTopText.Text = MacPaths.CompanyName;
        WhereTopText.Text = ServerConnection.IsOn ? $"Data on the main PC ({ServerConnection.ServerName})" : "Data on this Mac";
        VersionText.Text = "Version " + Ui.Version;

        // Pages only the Admin can use are not shown to the Accountant at all
        ActivityNav.IsVisible = UsersNav.IsVisible = SettingsNav.IsVisible = ReportsNav.IsVisible = Session.IsAdmin;
        ShowMe();
        GoTo("home");

        // Payment reminders while someone is signed in
        Opened += (_, _) => Reminders.Start(this);
        Closed += (_, _) => Reminders.Stop();
    }

    // ===== Notifications =====

    // The number of new notifications next to "Notifications" in the menu
    public async void RefreshNotifications()
    {
        try
        {
            var count = await Task.Run(() => Db.Notifications().UnreadCount());
            NotificationsNav.Content = count == 0 ? "Notifications" : $"Notifications  ({count})";
        }
        catch { /* only a count */ }
    }

    private Action? _toastAction;
    private DispatcherTimer? _toastTimer;

    // A short notice in the corner; it goes by itself after a while
    public void ShowToast(string title, string body, string? actionText, Action? action, bool warning, int seconds = 25)
    {
        ToastTitle.Text = title;
        ToastTitle.Foreground = new SolidColorBrush(Color.Parse(warning ? "#B42318" : "#1D2939"));
        ToastBody.Text = body;
        ToastAction.IsVisible = actionText != null;
        ToastAction.Content = actionText;
        _toastAction = action;
        ToastBox.IsVisible = true;

        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _toastTimer.Tick += (_, _) => { _toastTimer?.Stop(); ToastBox.IsVisible = false; };
        _toastTimer.Start();
    }

    private void ToastClose_Click(object? sender, RoutedEventArgs e) => ToastBox.IsVisible = false;

    private void ToastAction_Click(object? sender, RoutedEventArgs e)
    {
        ToastBox.IsVisible = false;
        _toastAction?.Invoke();
    }

    // Opens a page from elsewhere (Home, a notification)
    public void ShowPage(string page) => GoTo(page);

    // The Cheques page with a status filter, or with a new cheque started
    public void ShowCheques(string? status, bool writeNew = false)
    {
        if (GoTo("cheques") is ChequesView view) view.Start(status, writeNew);
    }

    public void OpenFindWindow() => _ = OpenFind();

    // The name, role and photo at the bottom of the menu
    private async void ShowMe()
    {
        var role = Session.IsAdmin ? "Admin" : "Accountant";
        UserText.Text = Session.DisplayName;
        RoleText.Text = role;
        AvatarHost.Content = Avatar.Make(38, Session.DisplayName, Session.UserName, null);
        try
        {
            var p = await Task.Run(() => Db.Profiles().Get(Session.UserName));
            if (!string.IsNullOrWhiteSpace(p.JobTitle)) RoleText.Text = $"{role}  ·  {p.JobTitle}";
            AvatarHost.Content = Avatar.Make(38, Session.DisplayName, Session.UserName, Avatar.ToBitmap(p.Photo));
        }
        catch { /* the initials stay */ }
    }

    private async void Profile_Click(object? sender, RoutedEventArgs e)
    {
        if (Accounts.Find(Session.UserName) is not { } me) return;
        var win = new ProfileWindow(me);
        await win.ShowDialog(this);
        if (win.Saved) ShowMe();
    }

    private async void ChangePassword_Click(object? sender, RoutedEventArgs e)
        => await new ChangePasswordWindow().ShowDialog(this);

    public void CloseAfterRestore()
    {
        Restored = true;
        Close();
    }

    private Control GoTo(string page)
    {
        Control view = page switch
        {
            "cheques" => new ChequesView(),
            "calendar" => new CalendarView(),
            "notifications" => new NotificationsView(),
            "reports" when Session.IsAdmin => new ReportsView(),
            "payees" => new PayeesView(),
            "banks" => new BankAccountsView(),
            "backup" => new BackupView(),
            "activity" when Session.IsAdmin => new ActivityLogView(),
            "users" when Session.IsAdmin => new UsersView(),
            "settings" when Session.IsAdmin => new SettingsView(),
            "printtest" => new PrintTestView(),
            _ => new HomeView()
        };
        PageHost.Content = view;
        foreach (var nav in new[] { HomeNav, ChequesNav, CalendarNav, NotificationsNav, PayeesNav, BanksNav, BackupNav, ActivityNav,
                                    ReportsNav, UsersNav, SettingsNav, PrintTestNav })
            nav.Classes.Set("selected", (string?)nav.Tag == page);
        return view;
    }

    // Cmd+F on a Mac (Ctrl+F on Windows) opens Find from any page
    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.F && (e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control)))
        {
            e.Handled = true;
            await OpenFind();
        }
    }

    private async void Find_Click(object? sender, RoutedEventArgs e) => await OpenFind();

    private bool _findOpen;

    private async Task OpenFind()
    {
        if (_findOpen) return;
        _findOpen = true;
        try
        {
            var win = new FindWindow();
            await win.ShowDialog(this);
            if (win.ChosenId is long id && GoTo("cheques") is ChequesView cheques) await cheques.Show(id);
        }
        finally { _findOpen = false; }
    }

    private void Nav_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string page }) GoTo(page);
    }

    private async void SignOut_Click(object? sender, RoutedEventArgs e)
    {
        if (!await Dialogs.YesNo(this, "Sign out now?", "Sign out")) return;
        try { Db.Audit("LOGOUT"); } catch { /* signing out must always work */ }
        SignedOut = true;
        Close();
    }
}
