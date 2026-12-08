using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

public partial class MainWindow : Window
{
    public bool SignedOut { get; private set; }

    private string _current = "home";
    private string? _chequeStatus;     // status filter for the next Cheques page (from the Home page)
    private bool _writeNew;            // open "Write cheque" as soon as the Cheques page shows
    private FindRequest? _request;     // what Find asked the next page to open

    public MainWindow()
    {
        InitializeComponent();
        // One fixed size (no maximize). Only on a very small screen does it shrink to fit.
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
        Title = $"{AppPaths.CompanyName}  ·  Cheque System" +
                (ServerConnection.IsOn ? $"  ·  data on {ServerConnection.ServerName}" : "");

        var isAdmin = Session.Role == "admin";
        // What this person's role allows (an older main PC without roles: what an accountant could always do)
        if (!isAdmin)
        {
            try { Session.Access = AppDb.Roles().AccessFor(Session.UserName); }
            catch { Session.Access = UserAccess.Standard; }
        }
        ShowMe();
        VersionText.Text = "Version " + UpdateService.CurrentVersion;
        StartClock();

        // Top bar: the open company, and where its data is
        CompanyTopText.Text = AppPaths.CompanyName;
        Cheque.Core.ChequePrintText.CompanyName = AppPaths.CompanyName;      // for a "Company name" data field on the cheque
        WhereTopText.Text = ServerConnection.IsOn ? $"Data on the main PC ({ServerConnection.ServerName})" : "On this PC";
        ShowCompanyLogo(null);
        Loaded += (_, _) => _ = LoadCompanyLogoAsync();

        // The account menu opens under the photo, lined up with its right edge (like other apps)
        AccountPopup.CustomPopupPlacementCallback = (popupSize, targetSize, _) => new[]
        {
            new System.Windows.Controls.Primitives.CustomPopupPlacement(
                new Point(targetSize.Width - popupSize.Width + 12, targetSize.Height - 4),
                System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)
        };

        // Pages only the Admin can use are not shown to anyone else at all; reports and the activity log
        // are shown when the person's role allows looking at them
        var adminOnly = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        NavActivity.Visibility = Perms.Show(Permissions.ActivityView);
        NavReports.Visibility = Perms.Show(Permissions.ReportsView);
        NavSettings.Visibility = adminOnly;
        NavUsers.Visibility = adminOnly;
        SideWriteButton.Visibility = Perms.Show(Permissions.ChequeWrite);
        SetMenuNarrow(MenuWasNarrow());

        Navigate("home");
        PreviewKeyDown += Shortcut_KeyDown;

        Loaded += (_, _) => Reminders.Start(this);      // payment reminders and new-version notices
        Loaded += (_, _) =>
        {
            // The first time each person signs in on this PC, show them around
            if (!TourDone()) Dispatcher.BeginInvoke(new Action(StartTour), DispatcherPriority.ApplicationIdle);
        };
        Loaded += (_, _) => _ = FindIndex.RefreshAsync();   // Find is ready the moment it is opened
        Loaded += (_, _) => RefreshMe();                     // the photo and job title, from the database
        Activated += (_, _) => Reminders.CheckUpdateIfStale(); // coming back to the program: look for a new version
        Closed += (_, _) => Reminders.Stop();
        Closed += (_, _) => FindIndex.Clear();
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageHost == null) return;      // fires once while the window is being built
        Navigate((string)((RadioButton)sender).Tag);
    }

    // Opens a page from code (Home page buttons, shortcuts) and highlights it in the menu
    public void GoTo(string key, string? chequeStatus = null, bool writeNew = false, FindRequest? request = null)
    {
        _chequeStatus = chequeStatus;
        _writeNew = writeNew;
        _request = request;

        var nav = new[] { NavHome, NavCheques, NavCalendar, NavNotifications, NavPayees, NavBanks, NavBackup, NavActivity, NavReports, NavUsers, NavSettings }
                  .FirstOrDefault(r => (string)r.Tag == key && r.Visibility == Visibility.Visible);
        if (nav != null && nav.IsChecked != true) nav.IsChecked = true;     // Nav_Checked opens the page
        else Navigate(key);
    }

    // ===== The menu: wide (icons and names) or narrow (icons only, the name shows beside the icon on hover) =====

    private bool _menuNarrow;
    private static string MenuFile => Path.Combine(AppPaths.DataDir, "ui", $"menu-narrow-{Session.UserName}");

    private void Collapse_Click(object sender, RoutedEventArgs e) => ToggleMenu();

    // The logo, when the menu is narrow: makes it wide again
    private void Brand_Click(object sender, MouseButtonEventArgs e)
    {
        if (_menuNarrow) ToggleMenu();
    }

    private void ToggleMenu()
    {
        SetMenuNarrow(!_menuNarrow, animate: true);
        try
        {
            // Each person's choice is kept on this PC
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

    // The menu slides to its new width (a quarter of a second, only the one panel moves). The names are hidden
    // before it narrows and shown after it has widened, so nothing is squeezed while it moves.
    private void SetMenuNarrow(bool narrow, bool animate = false)
    {
        _menuNarrow = narrow;
        var width = narrow ? 76.0 : 216.0;
        var move = ++_menuMove;
        if (!animate)
        {
            Sidebar.BeginAnimation(WidthProperty, null);
            Sidebar.Width = width;
            ShowMenuItems(narrow);
            return;
        }

        if (narrow) ShowMenuItems(true);
        var slide = new DoubleAnimation(Sidebar.ActualWidth, width, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        slide.Completed += (_, _) =>
        {
            if (move != _menuMove) return;                  // another click came first
            Sidebar.BeginAnimation(WidthProperty, null);
            Sidebar.Width = width;
            if (!narrow) ShowMenuItems(false);
        };
        Sidebar.BeginAnimation(WidthProperty, slide);
    }

    // Wide: the logo, the name and the button; every item with its name. Narrow: the logo and the icons only.
    private void ShowMenuItems(bool narrow)
    {
        SideDock.Margin = narrow ? new Thickness(10) : new Thickness(14, 14, 14, 12);
        BrandText.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        CollapseButton.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumnSpan(BrandPanel, narrow ? 2 : 1);
        BrandPanel.HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        BrandPanel.Cursor = narrow ? Cursors.Hand : null;
        BrandPanel.ToolTip = narrow ? NavTip("Make the menu wide") : null;

        // Narrow: only the icons, in the middle
        var label = (Style)FindResource("NavLabel");
        var icon = (Style)FindResource("NavIcon");
        foreach (var nav in NavPanel.Children.OfType<RadioButton>())
        {
            foreach (var text in Descendants(nav).OfType<TextBlock>())
            {
                if (text.Style == label) text.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
                else if (text.Style == icon) text.TextAlignment = narrow ? TextAlignment.Center : TextAlignment.Left;
            }
            nav.Padding = narrow ? new Thickness(0) : new Thickness(10, 0, 8, 0);
            nav.HorizontalContentAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            nav.ToolTip = narrow ? NavTip(System.Windows.Automation.AutomationProperties.GetName(nav)) : null;
        }

        // The number of new notifications sits on the bell when there is no room beside it
        Grid.SetColumn(BellBadge, narrow ? 0 : 2);
        BellBadge.HorizontalAlignment = narrow ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        BellBadge.VerticalAlignment = narrow ? VerticalAlignment.Top : VerticalAlignment.Center;
        BellBadge.Margin = narrow ? new Thickness(0, -6, -4, 0) : new Thickness(6, 0, 0, 0);
        BellBadge.MinWidth = narrow ? 16 : 20;
        BellBadge.Height = narrow ? 16 : 20;
        BellBadge.Padding = narrow ? new Thickness(4, 0, 4, 0) : new Thickness(6, 0, 6, 0);

        SideWriteText.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        SideWriteDivider.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        ClockFull.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        ClockCompact.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        ClockPanel.Padding = narrow ? new Thickness(2, 8, 2, 8) : new Thickness(14, 8, 12, 8);
        SideWriteButton.MinWidth = narrow ? 0 : 120;
        SideWriteButton.Padding = narrow ? new Thickness(0) : new Thickness(10, 0, 10, 0);
        SideWriteButton.ToolTip = narrow ? NavTip("Write a cheque  (Ctrl+N)") : "Write a new cheque (Ctrl+N)";
        UpdateBadgeTexts.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        UpdateBadge.ToolTip = narrow ? NavTip("A new version is available") : null;
    }

    private ToolTip NavTip(string text) => new() { Content = text, Style = (Style)FindResource("NavTip") };

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Descendants(child)) yield return deeper;
        }
    }

    // ===== The activity log check (Admin), beside the version number =====

    public void ShowLogCheck(bool ok, long? brokenAt)
    {
        if (Session.Role != "admin") return;
        var colour = ok ? Color.FromRgb(0x02, 0x7A, 0x48) : Color.FromRgb(0xB4, 0x23, 0x18);
        LogCheckText.Text = ok ? "Verified" : $"Altered (entry #{brokenAt})";
        LogCheckText.Foreground = new SolidColorBrush(colour);
        LogCheckGlyph.Text = ok ? "\uE83D" : "\uE7BA";
        LogCheckGlyph.Foreground = new SolidColorBrush(colour);
        LogCheckIcon.Background = new SolidColorBrush(ok ? Color.FromRgb(0xE7, 0xF6, 0xEC) : Color.FromRgb(0xFE, 0xF3, 0xF2));
        LogCheck.Visibility = Visibility.Visible;
    }

    private void LogCheck_Click(object sender, MouseButtonEventArgs e) => GoTo("activity");

    public void ShowDashboardCounts(int drafts, int printed, int voided)
    {
        HeaderDrafts.Text = $"{drafts} drafts";
        HeaderPrinted.Text = $"{printed} printed today";
        HeaderVoided.Text = $"{voided} voided";
        DashboardCounts.Visibility = Visibility.Visible;
    }

    // Clicking a count opens that list in Cheques
    private void HeaderDrafts_Click(object sender, MouseButtonEventArgs e) => GoTo("cheques", "DRAFT");
    private void HeaderPrinted_Click(object sender, MouseButtonEventArgs e) => GoTo("cheques", "PRINTED");
    private void HeaderVoided_Click(object sender, MouseButtonEventArgs e) => GoTo("cheques", "VOID");

    // ===== The sidebar clock =====

    private DispatcherTimer? _clock;

    // Ticks every second on the computer's own clock and time zone; the date rolls over by itself at midnight
    private void StartClock()
    {
        TickClock();
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => TickClock();
        _clock.Start();
        // If the user changes the time zone or the clock while we're open, pick it up straight away
        Microsoft.Win32.SystemEvents.TimeChanged += OnSystemTimeChanged;
        Closed += (_, _) =>
        {
            _clock?.Stop();
            _clock = null;
            Microsoft.Win32.SystemEvents.TimeChanged -= OnSystemTimeChanged;
        };
    }

    private void OnSystemTimeChanged(object? sender, EventArgs e)
    {
        System.Globalization.CultureInfo.CurrentCulture.ClearCachedData();
        TimeZoneInfo.ClearCachedData();
        Dispatcher.InvokeAsync(TickClock);
    }

    private void TickClock()
    {
        var now = DateTime.Now;
        var en = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        var hours = now.ToString("%h", en);
        var minutes = now.ToString("mm", en);
        var ampm = now.ToString("tt", en);

        ClockHours.Text = hours;
        ClockMinutes.Text = minutes;
        ClockAmPm.Text = ampm;
        ClockColon.Opacity = now.Second % 2 == 0 ? 1.0 : 0.25;   // the blinking colon
        ClockDay.Text = now.ToString("dddd, d", en) + DaySuffix(now.Day);
        ClockMonth.Text = now.ToString("MMMM yyyy", en);

        ClockCompactTime.Text = now.Day.ToString(en);            // narrow menu: the date comes first there too
        ClockCompactAmPm.Text = now.ToString("MMM", en);

        var spoken = $"{ClockDay.Text} {ClockMonth.Text}, {hours}:{minutes} {ampm}";
        ClockPanel.ToolTip = spoken;
        System.Windows.Automation.AutomationProperties.SetName(ClockPanel, spoken);
    }

    private static string DaySuffix(int day) => day % 100 is 11 or 12 or 13 ? "th" : (day % 10) switch
    {
        1 => "st",
        2 => "nd",
        3 => "rd",
        _ => "th"
    };

    // ===== The top bar =====

    private void TopFind_Click(object sender, RoutedEventArgs e) => OpenFind();
    private void TopDrafts_Click(object sender, RoutedEventArgs e) => GoTo("cheques", "DRAFT");

    // How many drafts are waiting to print, on the "Print drafts" button (again when a page opens or a cheque is saved)
    public async System.Threading.Tasks.Task RefreshDraftCountAsync()
    {
        try
        {
            var count = await System.Threading.Tasks.Task.Run(() => AppDb.Cheques().List(null, "DRAFT", 1000).Count);
            DraftCountText.Text = count > 99 ? "99+" : count.ToString();
            DraftCountBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch { DraftCountBadge.Visibility = Visibility.Collapsed; /* only a count */ }
    }

    private bool _hasLogo;

    // The company logo: a picture the Admin chose, or the company's initials
    private void ShowCompanyLogo(System.Windows.Media.ImageSource? logo)
    {
        CompanyInitials.Text = Avatar.Initials(AppPaths.CompanyName);
        CompanyLogoFill.Background = logo == null ? null : new ImageBrush(logo) { Stretch = Stretch.UniformToFill };
        _hasLogo = logo != null;
        CompanyInitials.Visibility = logo == null ? Visibility.Visible : Visibility.Collapsed;
        CompanyLogoBox.Background = logo == null ? (Brush)FindResource("AccentSoftBrush") : Brushes.White;
        CompanyLogoBox.BorderBrush = (Brush)FindResource("LineSoftBrush");
        CompanyLogoBox.BorderThickness = new Thickness(logo == null ? 0 : 1);
        CompanyLogoFill.CornerRadius = new CornerRadius(logo == null ? 22 : 21);

        var isAdmin = Session.Role == "admin";
        CompanyCard.Cursor = isAdmin ? Cursors.Hand : null;
        CompanyCard.ToolTip = isAdmin ? (logo == null ? "Click to add the company logo" : "Click to change or remove the company logo") : null;
    }

    private async System.Threading.Tasks.Task LoadCompanyLogoAsync()
    {
        try
        {
            var bytes = await System.Threading.Tasks.Task.Run(() => new SettingsService(AppDb.Open, Session.UserName).CompanyLogo());
            ShowCompanyLogo(PhotoHelper.ToImage(bytes));
        }
        catch { /* the initials stay */ }
    }

    // The Admin adds, changes or removes the logo. Everyone sees it (it is kept with the company's data).
    private void CompanyCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (Session.Role != "admin") return;
        if (!_hasLogo) { ChooseCompanyLogo(); return; }

        var menu = new ContextMenu { PlacementTarget = CompanyCard, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var change = new MenuItem { Header = "Change the logo…" };
        change.Click += (_, _) => ChooseCompanyLogo();
        var remove = new MenuItem { Header = "Remove the logo" };
        remove.Click += (_, _) => SaveCompanyLogo(null);
        menu.Items.Add(change);
        menu.Items.Add(remove);
        menu.IsOpen = true;
    }

    private void ChooseCompanyLogo()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose the company logo",
            Filter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            // The Admin moves and zooms it into the rounded square, the same way as a profile photo
            System.Windows.Media.Imaging.BitmapSource picture;
            Mouse.OverrideCursor = Cursors.Wait;
            try { picture = PhotoHelper.Load(dlg.FileName); }
            finally { Mouse.OverrideCursor = null; }
            var crop = new PhotoCropWindow(picture, logo: true) { Owner = this };
            if (crop.ShowDialog() != true || crop.Result == null) return;
            if (crop.Result.Length > SettingsService.MaxLogoBytes)
                throw new ArgumentException("That logo is too detailed to keep small. Please choose a simpler picture.");
            SaveCompanyLogo(crop.Result);
        }
        catch (ArgumentException ex)
        {
            MessageBox.Show(this, ex.Message, "Company logo", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not read that picture: " + ex.Message, "Company logo", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SaveCompanyLogo(byte[]? png)
    {
        try
        {
            new SettingsService(AppDb.Open, Session.UserName).SaveCompanyLogo(png);
            ShowCompanyLogo(PhotoHelper.ToImage(png));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not save the logo: " + ex.Message, "Company logo", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SideWrite_Click(object sender, RoutedEventArgs e)
    {
        if (Perms.Check(Permissions.ChequeWrite, this)) GoTo("cheques", writeNew: true);
    }

    // Ctrl+N writes a cheque, Ctrl+F opens Find, F5 loads the page again
    private void Shortcut_KeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;

        // During the tour: arrows move through it, Esc ends it, the usual shortcuts wait
        if (TourLayer.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape) EndTour();
            else if (e.Key == Key.Right) NextTourStep();
            else if (e.Key == Key.Left && _tourIndex > 0) ShowTourStep(_tourIndex - 1);
            else if (!(ctrl || e.Key == Key.F5)) return;
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.N)
        {
            if (Perms.Can(Permissions.ChequeWrite)) GoTo("cheques", writeNew: true);
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.F)
        {
            e.Handled = true;
            Dispatcher.BeginInvoke(new Action(() => OpenFind()));
        }
        else if (e.Key == Key.F5)
        {
            GoTo(_current);
            e.Handled = true;
        }
    }

    private void Navigate(string key)
    {
        _current = key;
        // The drafts / printed today / voided counts belong to the Home dashboard only. Hide them on every other
        // page; the Home page shows them again (with fresh numbers) when it loads.
        DashboardCounts.Visibility = Visibility.Collapsed;
        _ = RefreshDraftCountAsync();
        var status = _chequeStatus;
        var writeNew = _writeNew;
        var request = _request;
        _chequeStatus = null;
        _writeNew = false;
        _request = null;

        PageHost.Content = key switch
        {
            "payees" => new PayeesPage(),
            "home" => new HomePage(),
            "banks" => new BankAccountsPage(),
            "cheques" => new ChequesPage(status, writeNew, request),
            "calendar" => new CalendarPage(request?.Day),
            "notifications" => new NotificationsPage(),
            "activity" when Perms.Can(Permissions.ActivityView) => new ActivityLogPage(),
            "activity" => new PlaceholderPage("Not available", "Your role does not include the activity log. Ask the Admin if you need it."),
            "reports" when Perms.Can(Permissions.ReportsView) => new ReportsPage(),
            "settings" when Session.Role == "admin" => new SettingsPage(),
            "users" when Session.Role == "admin" => new UsersPage(),
            "reports" or "settings" => new PlaceholderPage("Not available", "Only the Admin can use this page."),
            "backup" => new BackupPage(),
            _ => new PlaceholderPage("Welcome", "Choose something from the menu on the left.")
        };
    }

    // ===== Me (the photo at the top right, and its menu) =====

    private ImageSource? _myPhoto;
    private string? _myTitle;

    private void ShowMe()
    {
        var role = Perms.RoleName;
        MyNameText.Text = Session.DisplayName;
        MyRoleText.Text = string.IsNullOrWhiteSpace(_myTitle) ? role : $"{role}  \u00B7  {_myTitle}";
        MyAvatarHost.Child = Avatar.Make(36, Session.DisplayName, Session.UserName, _myPhoto);
        MenuAvatarHost.Child = Avatar.Make(72, Session.DisplayName, Session.UserName, _myPhoto);
        TopNameText.Text = Session.DisplayName;
        TopRoleText.Text = role;
        MeButton.ToolTip = $"{Session.DisplayName} ({role})";
        UserText.Text = "Signed in as " + Session.DisplayName;
    }

    // Loads the photo and job title again (after "My profile" is saved)
    public async void RefreshMe()
    {
        var user = Session.UserName;
        try
        {
            var p = await System.Threading.Tasks.Task.Run(() => AppDb.Profiles().Get(user));
            _myPhoto = PhotoHelper.ToImage(p.Photo);
            _myTitle = p.JobTitle;
        }
        catch { /* the initials are shown instead */ }
        ShowMe();
    }

    private void MyProfile_Click(object sender, RoutedEventArgs e)
    {
        AccountPopup.IsOpen = false;
        var me = Accounts.Find(Session.UserName);
        if (me == null) return;
        new ProfileWindow(me) { Owner = this }.ShowDialog();
    }

    // ===== Find =====

    // Ctrl+F anywhere, or the Find button on Home: the Find window (payee, number, dates, amounts)
    public void OpenFind(string? text = null)
    {
        if (TourLayer.Visibility == Visibility.Visible || DialogOpen()) return;
        if (text != null) { OpenQuickSearch(text); return; }
        var win = new FindChequesWindow(this);
        win.ShowDialog();
        if (win.ChosenId is long id) GoTo("cheques", request: new FindRequest("open", id));
        else if (win.QuickSearchRequested) OpenQuickSearch(null);
    }

    // Quick search: type anything (payees, cheques, planned payments, accounts)
    public void OpenQuickSearch(string? text)
    {
        if (TourLayer.Visibility == Visibility.Visible || DialogOpen()) return;
        var win = new FindWindow(this, text);
        win.ShowDialog();
        if (win.ChosenEntry is FindEntry entry && win.ChosenAction is string action) OpenFound(entry, action);
    }

    // Opens what was chosen in Find, on the page where it lives
    private void OpenFound(FindEntry e, string action)
    {
        switch (e.Kind)
        {
            case FindKinds.Cheque:
                GoTo("cheques", request: new FindRequest(action, e.Id));
                break;
            case FindKinds.Payee when action == "write":
                GoTo("cheques", request: new FindRequest("write", e.Id,
                    Prefill: new ChequePrefill { PayeeId = e.Id, Date = DateTime.Today }));
                break;
            case FindKinds.Payee:
                GoTo("cheques", request: new FindRequest("search", e.Id, Text: e.Title));
                break;
            case FindKinds.Plan:
                GoTo("calendar", request: new FindRequest("day", e.Id, Day: e.Date ?? DateTime.Today));
                break;
            default:
                GoTo("banks");
                break;
        }
    }

    // ===== Guided tour =====
    // Dims the window, lights up one part at a time and explains it. Shown once to each person on this PC;
    // "Take the tour" in the menu shows it again. "Skip tour" or Esc ends it at any point.

    private record TourStep(string Title, string Text, Func<FrameworkElement?>? Target = null, string? Page = null);

    private List<TourStep> _tour = new();
    private int _tourIndex;

    private static string TourFile => Path.Combine(AppPaths.DataDir, "ui", $"tour-{Session.UserName}.done");

    private static bool TourDone()
    {
        try { return File.Exists(TourFile); }
        catch { return true; }
    }

    private static void MarkTourDone()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TourFile)!);
            File.WriteAllText(TourFile, "1");
        }
        catch { /* the tour then shows again next time; nothing else depends on it */ }
    }

    private FrameworkElement? InPage(string name) => (PageHost.Content as FrameworkElement)?.FindName(name) as FrameworkElement;

    private List<TourStep> TourSteps()
    {
        var steps = new List<TourStep>
        {
            new("Welcome to Cheque System",
                "This short tour shows you around. It takes about a minute. You can skip it now and take it again any time with \"Take the tour\" under your photo at the top right.",
                Page: "home"),
            new("The menu",
                "Every part of the program is one click away here. The page you are on is highlighted. The button at the top makes the menu narrow (icons only) or wide again.",
                () => NavPanel, "home"),
            new("Home",
                "Today at a glance: the payments that need doing, with the cheque form beside them to write and print a cheque straight away, and reminders such as a cheque book running out or a backup that is due.",
                () => NavHome, "home"),
            new("Write a cheque",
                "Start a new cheque here from any page, or press Ctrl+N. On Home the cheque form is ready to fill in. \"Save and print\" saves it and takes you straight to printing.",
                () => SideWriteButton, "home"),
            new("Find anything",
                "Find a cheque by payee, cheque number, date range, amount range, status or bank account. Fill in what you know and click Find. Press Ctrl+F on any page to open it.",
                () => FindButton, "home"),
            new("Bank accounts",
                "Start here the first time: add your bank account and its cheque books. \"Layout\" sets where each detail prints on that bank's cheque leaf.",
                () => NavBanks, "banks"),
            new("Payees",
                "The people and companies you pay. Add them one by one, or import a whole list from Excel.",
                () => NavPayees, "payees"),
            new("Cheques",
                "Every cheque you write: drafts, printed and void. Print a draft from its row. A mistake is voided, never deleted, so every leaf of the cheque book is accounted for.",
                () => NavCheques, "cheques"),
            new("Payment calendar",
                "Cheques by their date and the payments you know are coming, such as rent or suppliers. Add a planned payment once and you get a reminder in the corner of the screen before it is due, then write the cheque in one click.",
                () => NavCalendar, "calendar"),
            new("Notifications",
                "Every reminder and every new version of the program is kept here. The red number shows how many are new. A small notice also pops up in the corner of the screen when something new arrives.",
                () => NavNotifications, "notifications"),
            new("Before your first real cheque",
                "In the print window, do a \"Test print\" on plain paper and print the \"Alignment ruler\". Hold the paper over a real leaf against the light: if anything sits off its line, move it with the arrows, 0.5 mm per click.",
                Page: "cheques"),
            new("Backup",
                "Back up often, to a USB drive or another computer. A backup holds all your data, still encrypted. The Home page reminds you when one is due.",
                () => NavBackup, "backup"),
        };

        if (Perms.Can(Permissions.ActivityView))
            steps.Add(new("Activity log",
                "Every action by every person is recorded here and cannot be changed afterwards. Risky actions, such as voiding a printed cheque, are highlighted.",
                () => NavActivity, "activity"));
        if (Perms.Can(Permissions.ReportsView))
            steps.Add(new("Reports",
                "The cheque register, the daily report and the list of things worth checking, ready to save as PDF or Excel.",
                () => NavReports, "reports"));
        if (Session.Role == "admin")
        {
            steps.Add(new("Users",
                "Add each person here, with their own sign-in name and a temporary password, and choose their role: what they may do. They choose their own password the first time they sign in.",
                () => NavUsers, "users"));
            steps.Add(new("Settings",
                "Working hours and limits that flag unusual activity, program updates and your company details.",
                () => NavSettings, "settings"));
        }

        steps.Add(new("Your account",
            "Click your photo at the top right to edit your profile, change your password, take this tour again or sign out. A backup is made by itself when you sign out.",
            () => MeButton, "home"));
        steps.Add(new("You're all set",
            "That is the tour. Take it again any time with \"Take the tour\" under your photo at the top right.",
            Page: "home"));
        return steps;
    }

    private void Tour_Click(object sender, RoutedEventArgs e)
    {
        AccountPopup.IsOpen = false;
        StartTour();
    }

    private void StartTour()
    {
        if (!IsLoaded || TourLayer.Visibility == Visibility.Visible) return;
        _tour = TourSteps();
        TourLayer.Visibility = Visibility.Visible;
        ShowTourStep(0);
        TourNext.Focus();
    }

    private void EndTour()
    {
        TourLayer.Visibility = Visibility.Collapsed;
        MarkTourDone();
        GoTo("home");
    }

    private void NextTourStep()
    {
        if (_tourIndex >= _tour.Count - 1) EndTour();
        else ShowTourStep(_tourIndex + 1);
    }

    private void TourNext_Click(object sender, RoutedEventArgs e) => NextTourStep();
    private void TourBack_Click(object sender, RoutedEventArgs e) => ShowTourStep(_tourIndex - 1);
    private void TourSkip_Click(object sender, RoutedEventArgs e) => EndTour();
    private void TourLayer_SizeChanged(object sender, SizeChangedEventArgs e) => PlaceTour();

    private void ShowTourStep(int index)
    {
        if (_tour.Count == 0) return;
        _tourIndex = Math.Clamp(index, 0, _tour.Count - 1);
        var step = _tour[_tourIndex];
        if (step.Page != null && step.Page != _current) GoTo(step.Page);    // show the page being explained

        var first = _tourIndex == 0;
        var last = _tourIndex == _tour.Count - 1;
        TourStepText.Text = first ? "QUICK TOUR" : $"{_tourIndex} OF {_tour.Count - 1}";
        TourTitle.Text = step.Title;
        TourText.Text = step.Text;
        TourBack.Visibility = first || last ? Visibility.Collapsed : Visibility.Visible;
        TourSkip.Visibility = last ? Visibility.Collapsed : Visibility.Visible;
        TourNext.Content = first ? "Show me around" : last ? "Finish" : "Next";

        var accent = (Brush)FindResource("AccentBrush");
        var line = (Brush)FindResource("LineBrush");
        TourDots.Children.Clear();
        for (var i = 0; i < _tour.Count; i++)
            TourDots.Children.Add(new Border
            {
                Width = i == _tourIndex ? 18 : 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(0, 0, 5, 0),
                Background = i == _tourIndex ? accent : line
            });

        TourCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        Dispatcher.BeginInvoke(new Action(PlaceTour), DispatcherPriority.Loaded);   // after the page is laid out
    }

    // Cuts a lit-up hole round the part being explained and puts the card beside it
    private void PlaceTour()
    {
        if (TourLayer.Visibility != Visibility.Visible || _tour.Count == 0) return;
        var w = TourLayer.ActualWidth;
        var h = TourLayer.ActualHeight;
        if (w <= 0 || h <= 0) return;

        Rect? hole = null;
        var target = _tour[_tourIndex].Target?.Invoke();
        if (target != null && target.IsVisible && target.ActualWidth > 0)
        {
            try
            {
                var r = target.TransformToVisual(TourLayer).TransformBounds(new Rect(0, 0, target.ActualWidth, target.ActualHeight));
                r.Inflate(6, 6);
                hole = r;
            }
            catch (InvalidOperationException) { /* not on screen yet: show the card in the middle */ }
        }

        var whole = new RectangleGeometry(new Rect(0, 0, w, h));
        TourShade.Data = hole is Rect spot
            ? new CombinedGeometry(GeometryCombineMode.Exclude, whole, new RectangleGeometry(spot, 10, 10))
            : whole;

        TourCard.Measure(new Size(TourCard.Width, double.PositiveInfinity));
        var cw = TourCard.Width;
        var ch = TourCard.DesiredSize.Height;
        double left, top;

        if (hole is Rect s)
        {
            TourRing.Visibility = Visibility.Visible;
            Canvas.SetLeft(TourRing, s.Left);
            Canvas.SetTop(TourRing, s.Top);
            TourRing.Width = s.Width;
            TourRing.Height = s.Height;

            if (s.Right + 24 + cw <= w)                // room on the right (the menu): beside it
            {
                left = s.Right + 24;
                top = s.Top + s.Height / 2 - ch / 2;
            }
            else if (s.Bottom + 16 + ch <= h)          // otherwise below
            {
                left = s.Left;
                top = s.Bottom + 16;
            }
            else                                        // or above
            {
                left = s.Left;
                top = s.Top - 16 - ch;
            }
        }
        else
        {
            TourRing.Visibility = Visibility.Collapsed;
            left = (w - cw) / 2;
            top = (h - ch) / 2;
        }

        Canvas.SetLeft(TourCard, Math.Max(16, Math.Min(left, w - cw - 16)));
        Canvas.SetTop(TourCard, Math.Max(16, Math.Min(top, h - ch - 16)));
    }

    // ===== Notices (from Reminders) =====

    // True while a dialog of this window is open (printing, writing a cheque...): notices must not interrupt it
    private bool DialogOpen()
        => Application.Current.Windows.OfType<Window>().Any(w => w != this && w.Owner == this && w.IsVisible);

    private void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    // "Open calendar" on a notice
    public void ShowPage(string key)
    {
        BringToFront();
        if (DialogOpen() || TourLayer.Visibility == Visibility.Visible) return;
        GoTo(key);
    }

    // The red number next to Notifications in the menu
    public async void RefreshNotifications()
    {
        try
        {
            var count = await System.Threading.Tasks.Task.Run(() => AppDb.Notifications().UnreadCount());
            BellCount.Text = count > 99 ? "99+" : count.ToString();
            BellBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            NavNotifications.ToolTip = count == 0 ? null : $"{count} new";
        }
        catch { /* the number is only a help */ }
    }

    // ===== A new version =====

    private UpdateManifest? _offer;
    private string? _laterVersion;          // "Later" was clicked for this version (until the next sign-in)

    // Called as soon as the update check finds a newer version: the bar at the top and the badge in the menu
    public void ShowUpdateAvailable(UpdateManifest offer)
    {
        _offer = offer;
        var isAdmin = Session.Role == "admin";

        UpdateBadgeText.Text = $"Version {offer.Version}" + (isAdmin ? "  ·  click to install" : "  ·  ask the Admin");
        UpdateBadge.Visibility = Visibility.Visible;

        var first = (offer.Notes ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        UpdateBarTitle.Text = $"Version {offer.Version} is available  ·  you have {UpdateService.CurrentVersion}";
        UpdateBarText.Text = (isAdmin ? "" : "Ask the Admin to install it.  ") +
                             (first == null ? "Click “What's new” to see what changed." : "New: " + first.TrimStart('-', '•', ' '));
        UpdateNowButton.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        UpdateBar.Visibility = _laterVersion == offer.Version ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateLater_Click(object sender, RoutedEventArgs e)
    {
        _laterVersion = _offer?.Version;
        UpdateBar.Visibility = Visibility.Collapsed;      // the badge in the menu stays
    }

    private void UpdateNotes_Click(object sender, RoutedEventArgs e) => OpenUpdate();
    private void UpdateNow_Click(object sender, RoutedEventArgs e) => OpenUpdate();

    // The bar, a notice or the badge in the menu: the update window with the release notes first.
    // Nothing is installed until the Admin reads them and clicks Install.
    public void OpenUpdate()
    {
        BringToFront();
        if (DialogOpen())
        {
            MessageBox.Show(this, "Finish what you are doing first, then click “Update now” at the top of the page.",
                            "Program updates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        new UpdateWindow(_offer ?? Reminders.LatestOffer) { Owner = this }.ShowDialog();
    }

    private void UpdateBadge_Click(object sender, RoutedEventArgs e) => OpenUpdate();

    // Makes the program's button on the taskbar blink, when the program is not in front
    public void FlashTaskbar()
    {
        if (IsActive) return;
        try
        {
            var info = new FlashInfo
            {
                Size = (uint)Marshal.SizeOf<FlashInfo>(),
                Window = new WindowInteropHelper(this).Handle,
                Flags = 3 | 12,          // the caption and the taskbar button, until the window comes to the front
                Count = 5
            };
            FlashWindowEx(ref info);
        }
        catch { /* blinking is only a help */ }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FlashInfo info);

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        AccountPopup.IsOpen = false;
        new ChangePasswordWindow { Owner = this }.ShowDialog();
    }

    private void SignOut_Click(object sender, RoutedEventArgs e)
    {
        AccountPopup.IsOpen = false;
        SignOutNow();
    }

    private void SignOutNow()
    {
        try { AppAudit.Write("LOGOUT"); }
        catch { /* signing out must always work */ }

        EndBecauseSignedOut();
    }

    // Back to the sign-in screen (also when the server ended the sign-in)
    public void EndBecauseSignedOut()
    {
        SignedOut = true;
        foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w != this && w.Owner != null).ToList())
            w.Close();                       // dialogs left open are closed with it
        Close();
    }
}

// What Find asks a page to do: open a cheque, start one for a payee, show a day in the calendar...
public record FindRequest(string Action, long Id, string? Text = null, ChequePrefill? Prefill = null, DateTime? Day = null);