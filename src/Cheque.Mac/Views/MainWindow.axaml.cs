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
        ShowCompanyLogo(null);
        Opened += async (_, _) => await LoadCompanyLogoAsync();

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
        SideWriteButton.IsVisible = Perms.Can(Cheque.Core.Permissions.ChequeWrite);
        SetMenuNarrow(MenuWasNarrow());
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
            NotificationsLabel.Text = count == 0 ? "Notifications" : $"Notifications  ({count})";
            // The narrow menu shows the name only on hover: the count goes there too
            if (_menuNarrow) ToolTip.SetTip(NotificationsNav, NotificationsLabel.Text);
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

    // ===== The menu: wide (icons and names) or narrow (icons only, the name shows beside the icon on hover) =====

    private bool _menuNarrow;
    private static string MenuFile => Path.Combine(MacPaths.DataDir, "ui", $"menu-narrow-{Session.UserName}");

    private void Collapse_Click(object? sender, RoutedEventArgs e) => ToggleMenu();

    // The logo, when the menu is narrow: makes it wide again
    private void Brand_Released(object? sender, PointerReleasedEventArgs e)
    {
        if (_menuNarrow) ToggleMenu();
    }

    private void ToggleMenu()
    {
        SetMenuNarrow(!_menuNarrow, animate: true);
        try
        {
            // Each person's choice is kept on this Mac
            Directory.CreateDirectory(Path.GetDirectoryName(MenuFile)!);
            if (_menuNarrow) File.WriteAllText(MenuFile, "1");
            else if (File.Exists(MenuFile)) File.Delete(MenuFile);
        }
        catch { /* only a preference */ }
    }

    private static bool MenuWasNarrow()
    {
        try { return File.Exists(MenuFile); }
        catch { return false; }
    }

    private int _menuMove;      // the slide that is running (a second click starts a new one)

    // The menu slides to its new width (the Width transition in the window). The names are hidden before it
    // narrows and shown after it has widened, so nothing is squeezed while it moves.
    private void SetMenuNarrow(bool narrow, bool animate = false)
    {
        _menuNarrow = narrow;
        var move = ++_menuMove;
        if (!animate || narrow) ShowMenuItems(narrow);
        Sidebar.Width = narrow ? 76 : 240;
        if (animate && !narrow)
            DispatcherTimer.RunOnce(() => { if (move == _menuMove) ShowMenuItems(false); }, TimeSpan.FromMilliseconds(270));
    }

    // Wide: the logo, the name and the button; every item with its name. Narrow: the logo and the icons only.
    private void ShowMenuItems(bool narrow)
    {
        SideDock.Margin = narrow ? new Avalonia.Thickness(10, 20, 10, 16) : new Avalonia.Thickness(14, 20, 14, 16);
        BrandText.IsVisible = !narrow;
        CollapseButton.IsVisible = !narrow;
        Grid.SetColumnSpan(BrandPanel, narrow ? 2 : 1);
        BrandPanel.HorizontalAlignment = narrow ? Avalonia.Layout.HorizontalAlignment.Center : Avalonia.Layout.HorizontalAlignment.Left;
        BrandPanel.Cursor = narrow ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        ToolTip.SetTip(BrandPanel, narrow ? "Make the menu wide" : null);

        foreach (var nav in NavPanel.Children.OfType<Button>())
        {
            if (nav.Content is StackPanel panel)
                foreach (var label in panel.Children.OfType<TextBlock>().Where(t => t.Classes.Contains("navlabel")))
                {
                    label.IsVisible = !narrow;
                    ToolTip.SetTip(nav, narrow ? label.Text : null);
                }
            nav.HorizontalContentAlignment = narrow ? Avalonia.Layout.HorizontalAlignment.Center : Avalonia.Layout.HorizontalAlignment.Left;
            nav.Padding = narrow ? new Avalonia.Thickness(0, 7) : new Avalonia.Thickness(14, 7);
        }

        SideWriteText.IsVisible = !narrow;
        SideWriteButton.Padding = narrow ? new Avalonia.Thickness(0, 9) : new Avalonia.Thickness(12, 9);
    }

    private void SideWrite_Click(object? sender, RoutedEventArgs e) => ShowCheques(null, writeNew: true);

    // ===== The activity log check (Admin), beside the version number =====

    public void ShowLogCheck(bool ok, long? brokenAt)
    {
        if (!Session.IsAdmin) return;
        LogCheckText.Text = ok ? "✓ Verified" : $"⚠ Altered (entry #{brokenAt})";
        LogCheckText.Foreground = Brush.Parse(ok ? "#027A48" : "#B42318");
        LogCheckText.IsVisible = true;
    }

    private void LogCheck_Released(object? sender, PointerReleasedEventArgs e) => GoTo("activity");

    // ===== The top bar =====

    private void TopDrafts_Click(object? sender, RoutedEventArgs e) => ShowCheques("DRAFT");

    // How many drafts are waiting to print, on the "Print drafts" button (again when a page opens or a cheque is saved)
    public async void RefreshDraftCount()
    {
        try
        {
            var count = await Task.Run(() => Db.Cheques().List(null, "DRAFT", 1000).Count);
            DraftCountText.Text = count > 99 ? "99+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            DraftCountBadge.IsVisible = count > 0;
        }
        catch { DraftCountBadge.IsVisible = false; /* only a count */ }
    }

    // The company logo: a picture the Admin chose, or the company's initials
    private void ShowCompanyLogo(byte[]? png)
    {
        var logo = Avatar.ToBitmap(png);
        CompanyInitials.Text = Avatar.Initials(MacPaths.CompanyName);
        CompanyLogoImage.Source = logo;
        CompanyInitials.IsVisible = logo == null;
        CompanyLogoBox.Background = logo == null ? (IBrush)this.FindResource("AccentSoftBrush")! : Brushes.White;
        CompanyCard.Cursor = Session.IsAdmin ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        ToolTip.SetTip(CompanyCard, Session.IsAdmin
            ? (logo == null ? "Click to add the company logo" : "Click to change or remove the company logo") : null);
    }

    private async Task LoadCompanyLogoAsync()
    {
        try { ShowCompanyLogo(await Task.Run(() => Db.Settings().CompanyLogo())); }
        catch { /* the initials stay */ }
    }

    private static readonly Avalonia.Platform.Storage.FilePickerFileType LogoPictures =
        new("Pictures") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp" } };

    // The Admin adds, changes or removes the logo. Everyone sees it (it is kept with the company's data).
    private async void CompanyCard_Released(object? sender, PointerReleasedEventArgs e)
    {
        if (!Session.IsAdmin) return;
        if (CompanyLogoImage.Source != null)
        {
            // A small menu: change or remove
            var change = new MenuItem { Header = "Change the logo…" };
            change.Click += async (_, _) => await ChooseCompanyLogo();
            var remove = new MenuItem { Header = "Remove the logo" };
            remove.Click += (_, _) => SaveCompanyLogo(null);
            var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            menu.Items.Add(change);
            menu.Items.Add(remove);
            menu.ShowAt(CompanyCard);
            return;
        }
        await ChooseCompanyLogo();
    }

    private async Task ChooseCompanyLogo()
    {
        var path = await Files.PickOpen(this, "Choose the company logo", LogoPictures);
        if (path == null) return;
        try
        {
            // The Admin moves and zooms it into the rounded square, the same way as a profile photo
            var picture = await Task.Run(() => Avatar.Load(path));
            var crop = new PhotoCropWindow(picture, logo: true);
            await crop.ShowDialog(this);
            if (crop.Result == null) return;
            if (crop.Result.Length > Cheque.Data.SettingsService.MaxLogoBytes)
                throw new ArgumentException("That logo is too detailed to keep small. Please choose a simpler picture.");
            SaveCompanyLogo(crop.Result);
        }
        catch (ArgumentException ex) { await Dialogs.Info(this, ex.Message, "Company logo"); }
        catch (Exception ex) { await Dialogs.Info(this, "Could not read that picture: " + ex.Message, "Company logo"); }
    }

    private async void SaveCompanyLogo(byte[]? png)
    {
        try
        {
            await Task.Run(() => Db.Settings().SaveCompanyLogo(png));
            ShowCompanyLogo(png);
        }
        catch (Exception ex) { await Dialogs.Info(this, "Could not save the logo: " + ex.Message, "Company logo"); }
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
        AvatarHost.Content = Avatar.Make(32, Session.DisplayName, Session.UserName, null);
        MenuAvatarHost.Content = Avatar.Make(72, Session.DisplayName, Session.UserName, null);
        try
        {
            var p = await Task.Run(() => Db.Profiles().Get(Session.UserName));
            if (!string.IsNullOrWhiteSpace(p.JobTitle)) RoleText.Text = MyRoleText.Text = $"{role}  ·  {p.JobTitle}";
            var photo = Avatar.ToBitmap(p.Photo);
            AvatarHost.Content = Avatar.Make(32, Session.DisplayName, Session.UserName, photo);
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
        RefreshDraftCount();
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
