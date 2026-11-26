using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class NotificationTests
{
    [Fact]
    public void A_notification_is_added_once_and_each_person_has_their_own_unread_count()
    {
        var x = TestEnv.Create();
        var admin = new NotificationService(x.Open, "admin");
        var accountant = new NotificationService(x.Open, "accountant");

        Assert.True(admin.Add(NotificationKinds.Update, "update|9.9.9", "Version 9.9.9 is available", "Notes"));
        Assert.False(accountant.Add(NotificationKinds.Update, "update|9.9.9", "Version 9.9.9 is available", "Notes"));
        Assert.True(admin.Add(NotificationKinds.Payment, "pay|x", "Payment due", "LKR 1,000.00"));

        Assert.Equal(2, admin.UnreadCount());
        Assert.Equal(2, accountant.UnreadCount());

        var first = admin.List().First();
        admin.MarkRead(first.Id);
        Assert.Equal(1, admin.UnreadCount());
        Assert.Equal(2, accountant.UnreadCount());          // the other person still sees it as new
        Assert.Single(admin.List(unreadOnly: true));
        Assert.Single(admin.List(kind: NotificationKinds.Update));

        accountant.MarkAllRead();
        Assert.Equal(0, accountant.UnreadCount());
    }

    [Fact]
    public void Payment_reminders_become_done_when_no_longer_due_and_old_versions_when_installed()
    {
        var x = TestEnv.Create();
        var svc = new NotificationService(x.Open, "admin");
        svc.Add(NotificationKinds.Payment, "pay|a", "A", "");
        svc.Add(NotificationKinds.Payment, "pay|b", "B", "");
        svc.Add(NotificationKinds.Update, "update|1.0.1", "Version 1.0.1", "");
        svc.Add(NotificationKinds.Update, "update|2.0.0", "Version 2.0.0", "");

        Assert.Equal(1, svc.ResolvePayments(new[] { "pay|a" }));    // b was written or skipped
        svc.ResolveUpdates("1.5.0");

        var all = svc.List();
        Assert.False(all.Single(n => n.Key == "pay|a").IsDone);
        Assert.True(all.Single(n => n.Key == "pay|b").IsDone);
        Assert.True(all.Single(n => n.Key == "update|1.0.1").IsDone);
        Assert.False(all.Single(n => n.Key == "update|2.0.0").IsDone);
        Assert.Equal(2, svc.UnreadCount());                          // done ones are not counted
    }

    [Fact]
    public void A_planned_payment_gives_a_clear_reminder_and_old_finished_ones_are_tidied_away()
    {
        var item = new CalendarItem
        {
            Date = new DateTime(2026, 12, 5), Kind = CalendarItem.Overdue, PayeeName = "ABC Traders",
            AmountCents = 2_500_000, PlannedId = 7, Note = "Office rent"
        };
        var (key, title, body) = NotificationItem.ForPayment(item);
        Assert.Equal("pay|OVERDUE|7||2026-12-05", key);
        Assert.Equal("Overdue: ABC Traders", title);
        Assert.Contains("25,000.00", body);
        Assert.Contains("Office rent", body);

        var x = TestEnv.Create();
        var svc = new NotificationService(x.Open, "admin");
        svc.Add(NotificationKinds.Payment, "pay|old", "Old", "");
        svc.Add(NotificationKinds.Payment, "pay|old-unread", "Old but not read", "");
        using (var c = x.Open())
            c.Execute("UPDATE notification SET created_at = @t", new { t = DateTime.UtcNow.AddDays(-200).ToString("o") });
        svc.MarkRead(svc.List().Single(n => n.Key == "pay|old").Id);

        svc.Tidy();
        Assert.Equal("pay|old-unread", Assert.Single(svc.List()).Key);   // never removed before someone saw it
        Assert.Equal("Today 09:05", NotificationItem.When(DateTime.Today.AddHours(9).AddMinutes(5).ToUniversalTime().ToString("o"),
                                                            DateTime.Today.AddHours(15)));
    }
}
