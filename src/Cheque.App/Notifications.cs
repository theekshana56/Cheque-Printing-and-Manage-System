using System;
using System.Collections.Generic;
using System.Linq;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Cheque.Core;

namespace Cheque.App;

// Shows small notices in the bottom-right corner of the screen, newest at the bottom
public static class Notifier
{
    private static readonly List<ToastWindow> Shown = new();

    public static void Show(string icon, string title, string body, string? actionText = null, Action? action = null,
                            string? key = null, bool warning = false, int seconds = 20)
    {
        if (Application.Current == null) return;

        // A newer notice of the same kind replaces the old one
        if (key != null)
            foreach (var old in Shown.Where(t => t.Key == key).ToList()) old.Close();

        var toast = new ToastWindow(icon, title, body, actionText, action, key, warning, seconds)
        {
            Left = -10000,
            Top = -10000
        };
        toast.SizeChanged += (_, _) => Arrange();
        toast.Closed += (_, _) => { Shown.Remove(toast); Arrange(); };
        Shown.Add(toast);
        toast.Show();
        Arrange();

        try { SystemSounds.Asterisk.Play(); }
        catch { /* no sound is fine */ }
    }

    public static void CloseAll()
    {
        foreach (var t in Shown.ToList()) t.Close();
    }

    private static void Arrange()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom;
        for (var i = Shown.Count - 1; i >= 0; i--)
        {
            var t = Shown[i];
            var h = t.ActualHeight > 0 ? t.ActualHeight : 170;
            t.Left = area.Right - t.Width;
            t.Top = bottom - h;
            bottom -= h - 14;             // the window's own transparent margin keeps the gap
        }
    }
}

// Checks, while someone is signed in, for payments that are due and for a new version of the program.
// Each finding goes into the Notifications list (once), and a notice pops up in the corner when it is new.
public static class Reminders
{
    private const string CalendarIcon = "";
    private const string UpdateIcon = "";

    // How often to look. A new version is noticed within this time of being published.
    public static readonly TimeSpan PaymentEvery = TimeSpan.FromMinutes(30);
    // A new release on GitHub shows up within about two minutes (and at once when someone comes back to the program)
    public static readonly TimeSpan UpdateEvery = TimeSpan.FromMinutes(2);

    // The newest version found, for the update bar and the update window
    public static UpdateManifest? LatestOffer { get; private set; }
    private static DateTime _lastUpdateCheck = DateTime.MinValue;

    private static DispatcherTimer? _timer;
    private static MainWindow? _main;
    private static bool _firstPaymentCheck;
    private static string? _shownVersion;
    private static DateTime _nextPayments, _nextUpdate, _nextEmail, _nextDaily;
    private static bool _busyPayments, _busyUpdate;

    public static void Start(MainWindow main)
    {
        Stop();
        _main = main;
        _firstPaymentCheck = true;                         // remind once after every sign-in
        _shownVersion = null;
        _nextPayments = DateTime.Now.AddSeconds(4);
        _nextUpdate = DateTime.Now.AddSeconds(3);             // right after sign-in
        _nextEmail = DateTime.Now.AddSeconds(30);         // emails waiting from before (e.g. queued at sign-out)
        _nextDaily = DateTime.Now.AddSeconds(60);

        // Finished items from long ago are cleared away, and notices about an installed version are marked done
        _ = Task.Run(() =>
        {
            try
            {
                var svc = AppDb.Notifications();
                svc.ResolveUpdates(UpdateService.CurrentVersion);
                svc.Tidy();
            }
            catch { /* tidying is not important */ }
        });

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        main.RefreshNotifications();
    }

    public static void Stop()
    {
        _timer?.Stop();
        _timer = null;
        _main = null;
        Notifier.CloseAll();
    }

    // When the program comes back to the front: look for a new version if the last look was over a minute ago
    public static void CheckUpdateIfStale()
    {
        if (_main != null && DateTime.Now - _lastUpdateCheck > TimeSpan.FromMinutes(1)) _nextUpdate = DateTime.Now;
    }

    // Look again soon, for example after a planned payment was added
    public static void CheckSoon() => _nextPayments = DateTime.Now.AddSeconds(2);

    // Send waiting emails soon, for example after a cheque was printed
    public static void SendEmailSoon() => _nextEmail = DateTime.Now.AddSeconds(3);

    private static void Tick()
    {
        if (_main == null) return;
        var now = DateTime.Now;

        if (now >= _nextPayments && !_busyPayments)
        {
            _nextPayments = now + PaymentEvery;
            _ = CheckPaymentsAsync();
        }
        if (now >= _nextUpdate && !_busyUpdate)
        {
            _nextUpdate = now + UpdateEvery;
            _ = CheckUpdateAsync();
        }
        if (now >= _nextEmail)
        {
            _nextEmail = now.AddMinutes(1);
            _ = EmailSender.SendDueAsync();
        }
        if (now >= _nextDaily)
        {
            _nextDaily = now.AddMinutes(5);
            _ = EmailJobs.CheckDailyAsync();
        }
    }

    private static async Task CheckPaymentsAsync()
    {
        _busyPayments = true;
        try
        {
            var (due, added) = await Task.Run(() =>
            {
                var items = AppDb.Calendar().DueSoon(DateTime.Today);
                var svc = AppDb.Notifications();
                var keys = new List<string>();
                var freshItems = new List<CalendarItem>();
                foreach (var i in items)
                {
                    var (key, title, body) = NotificationItem.ForPayment(i);
                    keys.Add(key);
                    if (svc.Add(NotificationKinds.Payment, key, title, body)) freshItems.Add(i);
                }
                svc.ResolvePayments(keys);                 // the ones no longer due become "Done"

                // Cheques not cleared after 5 months, and notices about cheques that are dealt with
                try
                {
                    AppDb.Cheques().AutoClear();       // printed cheques taken as cleared after the days the Admin set
                    AppDb.Cheques().RefreshFollowUps();
                }
                catch { /* follow-ups are extra */ }

                // Payment reminders by email to each Admin and accountant, a few days before the due date
                try { if (EmailPeople.QueueDueReminders() > 0) SendEmailSoon(); }
                catch { /* email is extra */ }
                return (items, freshItems.Count);
            });
            if (_main == null) return;
            _main.RefreshNotifications();

            var first = _firstPaymentCheck;
            _firstPaymentCheck = false;
            if (due.Count == 0 || (!first && added == 0)) return;

            var lines = due.Take(3).Select(i => $"• {i.Date:d MMM}  {i.PayeeName}  {i.AmountText}").ToList();
            if (due.Count > 3) lines.Add($"and {due.Count - 3} more");
            var overdue = due.Any(i => i.Kind == CalendarItem.Overdue);

            Notifier.Show(CalendarIcon,
                overdue ? "Payments need attention" : "Payments coming up",
                CalendarRules.ReminderText(due) + "\n" + string.Join("\n", lines),
                "Open calendar", () => _main?.ShowPage("calendar"),
                key: "payments", warning: overdue, seconds: 25);
        }
        catch { /* a reminder must never get in the way of work */ }
        finally { _busyPayments = false; }
    }

    // Asks the update server quietly; says something only when there is a newer version
    private static async Task CheckUpdateAsync()
    {
        if (UpdateService.PublicKey() == null) return;
        _busyUpdate = true;
        _lastUpdateCheck = DateTime.Now;
        try
        {
            var offer = await UpdateService.CheckAsync(UpdateService.UpdateAddress, CancellationToken.None);
            if (_main == null || !UpdateRules.IsNewer(offer.Version, UpdateService.CurrentVersion)) return;
            LatestOffer = offer;

            var isAdmin = Session.Role == "admin";
            var note = (offer.Notes ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
            if (note != null && note.Length > 140) note = note[..137] + "…";

            var title = $"Version {offer.Version} is available";
            var listBody = $"You have {UpdateService.CurrentVersion}." + (note == null ? "" : " " + note) +
                           " The Admin can install it from here or from Settings → Program updates.";
            var added = await Task.Run(() => AppDb.Notifications().Add(
                NotificationKinds.Update, "update|" + offer.Version, title, listBody));

            _main.ShowUpdateAvailable(offer);
            _main.RefreshNotifications();
            if (!added && _shownVersion == offer.Version) return;      // a pop-up once per sign-in, and at once when it is new
            _shownVersion = offer.Version;
            _main.FlashTaskbar();

            var body = $"Version {offer.Version} is ready to install. You have {UpdateService.CurrentVersion}." +
                       (note == null ? "" : "\n" + note) +
                       (isAdmin ? "" : "\nAsk the Admin to install it.");

            Notifier.Show(UpdateIcon, "A new version is available", body,
                isAdmin ? "See what's new and update" : "See what's new",
                () => _main?.OpenUpdate(),
                key: "update", seconds: 30);
        }
        catch
        {
            _nextUpdate = DateTime.Now.AddMinutes(3);       // no internet just now: try again a bit later
        }
        finally { _busyUpdate = false; }
    }
}
