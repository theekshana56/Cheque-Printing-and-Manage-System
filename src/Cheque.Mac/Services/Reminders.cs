using Avalonia.Threading;
using Cheque.Core;
using Cheque.Mac.Views;

namespace Cheque.Mac;

// While someone is signed in: looks for payments that are due, puts each one in Notifications (once),
// and shows a notice in the corner after signing in and when something new comes up (like Windows)
public static class Reminders
{
    private static readonly TimeSpan PaymentEvery = TimeSpan.FromMinutes(30);

    private static DispatcherTimer? _timer;
    private static MainWindow? _main;
    private static bool _first;
    private static bool _busy;
    private static DateTime _next, _nextEmail, _nextDaily, _nextUpdate;
    private static string? _shownVersion;
    private static bool _busyUpdate;

    // The newest Mac version found by the quiet check (Settings > Program updates shows it too)
    public static Cheque.Core.UpdateManifest? LatestOffer { get; private set; }

    public static void Start(MainWindow main)
    {
        Stop();
        _main = main;
        _first = true;                                     // a reminder once after every sign-in
        _next = DateTime.Now.AddSeconds(4);
        _nextEmail = DateTime.Now.AddSeconds(30);          // emails waiting from before (e.g. queued at sign-out)
        _nextDaily = DateTime.Now.AddSeconds(60);
        _nextUpdate = DateTime.Now.AddSeconds(90);         // a quiet look for a newer Mac version
        _shownVersion = null;                              // the update notice once per sign-in
        _ = Task.Run(() =>
        {
            try { Db.Notifications().Tidy(); }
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
    }

    // Look again soon, for example after a planned payment was added
    public static void CheckSoon() => _next = DateTime.Now.AddSeconds(2);

    // Send waiting emails soon, for example after a cheque was printed
    public static void SendEmailSoon() => _nextEmail = DateTime.Now.AddSeconds(3);

    private static void Tick()
    {
        if (_main == null) return;
        var now = DateTime.Now;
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
        if (!_busyUpdate && now >= _nextUpdate)
        {
            _nextUpdate = now.AddHours(6);
            _ = CheckUpdateAsync();
        }
        if (_busy || now < _next) return;
        _next = now + PaymentEvery;
        _ = CheckPaymentsAsync();
    }

    // Asks the update server quietly; says something only when there is a newer Mac version.
    // Nothing goes into the company's notifications list: Windows PCs share it, and this update is for Macs only.
    private static async Task CheckUpdateAsync()
    {
        _busyUpdate = true;
        try
        {
            var offer = await MacUpdates.CheckAsync(CancellationToken.None);
            if (_main == null || !MacUpdates.IsNewer(offer)) return;
            LatestOffer = offer;
            if (_shownVersion == offer.Version) return;
            _shownVersion = offer.Version;

            var note = (offer.Notes ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
            if (note != null && note.Length > 140) note = note[..137] + "…";
            var main = _main;
            main.ShowToast("A new version is available",
                $"Version {offer.Version} for Mac is ready. You have {MacUpdates.CurrentVersion}." +
                (note == null ? "" : "\n" + note) + (Session.IsAdmin ? "" : "\nAsk the Admin to install it."),
                Session.IsAdmin ? "Open Program updates" : null,
                Session.IsAdmin ? () => main.ShowPage("settings") : null,
                false, 30);
        }
        catch { /* no internet, or nothing published yet: try again later */ }
        finally { _busyUpdate = false; }
    }

    private static async Task CheckPaymentsAsync()
    {
        _busy = true;
        try
        {
            var (due, added) = await Task.Run(() =>
            {
                var items = Db.Calendar().DueSoon(DateTime.Today);
                var svc = Db.Notifications();
                var keys = new List<string>();
                var fresh = 0;
                foreach (var i in items)
                {
                    var (key, title, body) = NotificationItem.ForPayment(i);
                    keys.Add(key);
                    if (svc.Add(NotificationKinds.Payment, key, title, body)) fresh++;
                }
                svc.ResolvePayments(keys);                 // the ones no longer due become "Done"

                // Cheques not cleared after 5 months, and notices about cheques that are dealt with
                try
                {
                    Db.Cheques().AutoClear();          // printed cheques taken as cleared after the days the Admin set
                    Db.Cheques().RefreshFollowUps();
                }
                catch { /* follow-ups are extra */ }

                // Payment reminders by email to each Admin and accountant, a few days before the due date
                try { if (EmailPeople.QueueDueReminders() > 0) SendEmailSoon(); }
                catch { /* email is extra */ }
                return (items, fresh);
            });
            if (_main == null) return;
            _main.RefreshNotifications();

            var first = _first;
            _first = false;
            if (due.Count == 0 || (!first && added == 0)) return;

            var lines = due.Take(3).Select(i => $"• {i.Date:d MMM}  {i.PayeeName}  {i.AmountText}").ToList();
            if (due.Count > 3) lines.Add($"and {due.Count - 3} more");
            var overdue = due.Any(i => i.Kind == CalendarItem.Overdue);
            var main = _main;
            main.ShowToast(overdue ? "Payments need attention" : "Payments coming up",
                           CalendarRules.ReminderText(due) + "\n" + string.Join("\n", lines),
                           "Open calendar", () => main.ShowPage("calendar"), overdue);
        }
        catch { /* a reminder must never get in the way of work */ }
        finally { _busy = false; }
    }
}
