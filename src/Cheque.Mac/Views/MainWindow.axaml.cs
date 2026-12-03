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
        Cheque.Core.ChequePrintText.CompanyName = MacPaths.CompanyName;      // for a "Company name" data field on the cheque
        WhereTopText.Text = ServerConnection.IsOn ? $"Data on the main PC ({ServerConnection.ServerName})" : "Data on this Mac";
        VersionText.Text = "Version " + Ui.Version;

        // What this person's role allows (an older main PC without roles: what an accountant could always do)
        if (!Session.IsAdmin)
        {
            try { Session.Access = Db.Roles().AccessFor(Session.UserName); }
            catch { Session.Access = Cheque.Core.UserAccess.Standard; }
        }

        // Pages only the Admin can use are not shown to anyone else at all; reports and the activity log are
        // shown when the person's role allows looking at them
        UsersNav.IsVisible = SettingsNav.IsVisible = Session.IsAdmin;
        ActivityNav.IsVisible = Perms.Can(Cheque.Core.Permissions.ActivityView);
        ReportsNav.IsVisible = Perms.Can(Cheque.Core.Permissions.ReportsView);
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
        if (writeNew && !Perms.Allowed(Cheque.Core.Permissions.ChequeWrite, this)) return;
        if (GoTo("cheques") is ChequesView view) view.Start(status, writeNew);
    }

    // Shows the cheques that match a text (e.g. one payee's drafts, from Payees › Delete)
    public void ShowChequesFor(string text, string? status = null)
    {
        if (GoTo("cheques") is ChequesView view) view.SearchFor(text, status);
    }

    public void OpenFindWindow() => _ = OpenFind();

    // Opens one cheque (from a notification): a draft for editing, any other on the print screen
    public async void OpenCheque(long chequeId)
    {
        try
        {
            if (GoTo("cheques") is ChequesView cheques) await cheques.Show(chequeId);
        }
        catch (Exception ex) { await Dialogs.Warn(this, "Could not open the cheque: " + ex.Message); }
    }

    // The name, role and photo at the bottom of the menu
    private async void ShowMe()
    {
        var role = Perms.RoleName;
        UserText.Text = MyNameText.Text = Session.DisplayName;
        RoleText.Text = MyRoleText.Text = role;
        AvatarHost.Content = Avatar.Make(36, Session.DisplayName, Session.UserName, null);
        MenuAvatarHost.Content = Avatar.Make(72, Session.DisplayName, Session.UserName, null);
        try
        {
            var p = await Task.Run(() => Db.Profiles().Get(Session.UserName));
            if (!string.IsNullOrWhiteSpace(p.JobTitle)) RoleText.Text = MyRoleText.Text = $"{role}  ·  {p.JobTitle}";
            var photo = Avatar.ToBitmap(p.Photo);
            AvatarHost.Content = Avatar.Make(36, Session.DisplayName, Session.UserName, photo);
            MenuAvatarHost.Content = Avatar.Make(72, Session.DisplayName, Session.UserName, photo);
        }
        catch { /* the initials stay */ }
    }

    private async void Profile_Click(object? sender, RoutedEventArgs e)
    {
        MeButton.Flyout?.Hide();
        if (Accounts.Find(Session.UserName) is not { } me) return;
        var win = new ProfileWindow(me);
        await win.ShowDialog(this);
        if (win.Saved) ShowMe();
    }

    private async void ChangePassword_Click(object? sender, RoutedEventArgs e)
    {
        MeButton.Flyout?.Hide();
        await new ChangePasswordWindow().ShowDialog(this);
    }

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
            "reports" when Perms.Can(Cheque.Core.Permissions.ReportsView) => new ReportsView(),
            "payees" => new PayeesView(),
            "banks" => new BankAccountsView(),
            "backup" => new BackupView(),
            "activity" when Perms.Can(Cheque.Core.Permissions.ActivityView) => new ActivityLogView(),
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
        MeButton.Flyout?.Hide();
        if (!await Dialogs.YesNo(this, "Sign out now?", "Sign out")) return;
        try { Db.Audit("LOGOUT"); } catch { /* signing out must always work */ }
        SignedOut = true;
        Close();
    }
}
