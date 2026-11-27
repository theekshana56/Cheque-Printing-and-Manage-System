using Cheque.Core;
using Cheque.Data;
using Cheque.Security;
using Dapper;
using Xunit;

public class EmailTests
{
    private static readonly byte[] Master = Convert.FromHexString(new string('a', 64));

    // Email set up through a mail server, with every kind of email turned on
    private static EmailService TurnOn(TestEnv x)
    {
        var svc = new EmailService(x.Open, "admin", Master);
        svc.Save(new EmailSettings
        {
            Provider = EmailProviders.Smtp,
            SmtpHost = "smtp.example.lk",
            FromAddress = "cheques@example.lk",
            SmtpUser = "cheques@example.lk",
            Recipients = new() { "owner@example.lk" },
            Enabled = EmailKinds.Choosable.ToHashSet()
        }, "secret-password");
        return svc;
    }

    private static List<OutboxRow> Outbox(TestEnv x) => new EmailService(x.Open, "admin", Master).Recent();

    [Fact]
    public void Addresses_are_checked_and_emails_are_safe_html()
    {
        var (good, bad) = EmailRules.ParseList("Owner@Example.lk, accounts@example.lk; owner@example.lk  not-an-email");
        Assert.Equal(new[] { "owner@example.lk", "accounts@example.lk" }, good);
        Assert.Equal(new[] { "not-an-email" }, bad);

        var (subject, html) = EmailTemplates.PaymentAdvice("ABC <Pvt> Ltd", "Silva & Sons", "000123", 2_500_000, "2026-12-03", "Commercial Bank");
        Assert.Contains("000123", subject);
        Assert.Contains("LKR 25,000.00", html);
        Assert.Contains("Silva &amp; Sons", html);
        Assert.Contains("ABC &lt;Pvt&gt; Ltd", html);
        Assert.DoesNotContain("<Pvt>", html);
    }

    [Fact]
    public void Settings_are_saved_and_the_password_is_encrypted()
    {
        var x = TestEnv.Create();
        var svc = TurnOn(x);

        var s = svc.Load();
        Assert.True(s.Connected);
        Assert.True(s.HasSmtpPassword);
        Assert.True(s.IsOn(EmailKinds.DailySummary));
        Assert.Equal("secret-password", svc.SmtpPassword());

        using var c = x.Open();
        var stored = c.ExecuteScalar<string>("SELECT setting_value FROM app_setting WHERE setting_key = 'email.smtp_password'");
        Assert.DoesNotContain("secret", stored);

        Assert.Throws<ArgumentException>(() => svc.Save(new EmailSettings
        {
            Provider = EmailProviders.Smtp, SmtpHost = "smtp.example.lk", FromAddress = "cheques@example.lk",
            Enabled = new() { EmailKinds.Alert }                  // alerts on, but nobody to send them to
        }));
    }

    [Fact]
    public void A_printed_cheque_sends_advice_to_a_payee_with_an_email_address()
    {
        var x = TestEnv.Create();
        TurnOn(x);
        var payee = x.Payees.Search("ABC", true).Single();
        payee.Email = "Accounts@ABC.lk";
        x.Payees.Update(payee);

        var id = x.NewDraft(2_500_000);
        x.Cheques.MarkPrinted(id, "Test printer", null);

        var advice = Outbox(x).Single(r => r.Kind == EmailKinds.PaymentAdvice);
        Assert.Equal("accounts@abc.lk", advice.ToList);
        Assert.Contains("000101", advice.Subject);

        Assert.Throws<InvalidOperationException>(() => { payee.Email = "not an email"; x.Payees.Update(payee); });
    }

    [Fact]
    public void Payment_reminders_go_to_each_person_once_a_few_days_before_the_due_date()
    {
        var x = TestEnv.Create();
        TurnOn(x);                                     // reminders 3 days before (the default)
        var cal = new CalendarService(x.Open, "admin");
        cal.AddPlanned(new PlannedPayment { PayeeId = x.Payee, AmountCents = 2_500_000, Repeat = Repeats.Once,
                                            FirstDate = CalendarRules.Day(DateTime.Today.AddDays(2)) });
        cal.AddPlanned(new PlannedPayment { PayeeId = x.Payee, AmountCents = 100_000, Repeat = Repeats.Once,
                                            FirstDate = CalendarRules.Day(DateTime.Today.AddDays(6)) });

        var people = new List<EmailPerson>
        {
            new("Theekshana", "theekshana@crange.lk"),
            new("Nimal Perera", "nimal@crange.lk"),
            new(null, "THEEKSHANA@crange.lk")           // the same person in the office list: one email only
        };
        var svc = new EmailService(x.Open, "admin", Master);
        var items = cal.Items(DateTime.Today, DateTime.Today.AddDays(7));

        Assert.Equal(2, svc.QueueDueReminders(items, people));       // only the payment 2 days away, to two people
        Assert.Equal(0, svc.QueueDueReminders(items, people));       // never twice

        var sent = Outbox(x).Where(r => r.Kind == EmailKinds.Reminder).ToList();
        Assert.Equal(2, sent.Count);
        Assert.All(sent, r => Assert.StartsWith("Payment due in 2 days: ABC Traders", r.Subject));
        Assert.Contains(sent, r => r.ToList == "nimal@crange.lk");
    }

    [Fact]
    public void Risky_actions_send_an_alert_and_failed_emails_are_retried_then_given_up()
    {
        var x = TestEnv.Create();
        var svc = TurnOn(x);

        using (var c = x.Open()) new AuditWriter(c).Write("admin", "USER_REMOVED", "Nimal Perera (nimal)");
        using (var c = x.Open()) new AuditWriter(c).Write("admin", "PAYEE_ADDED", "XYZ");     // not an alert

        var alerts = Outbox(x).Where(r => r.Kind == EmailKinds.Alert).ToList();
        Assert.Contains(alerts, r => r.Subject.StartsWith("Security alert") && r.ToList == "owner@example.lk");
        Assert.DoesNotContain(alerts, r => r.Subject.Contains("XYZ"));

        // The same keyed email is never queued twice
        Assert.True(svc.Queue(EmailKinds.Backup, new[] { "owner@example.lk" }, "Backup", "<p>x</p>", "backup:2026-11-26"));
        Assert.False(svc.Queue(EmailKinds.Backup, new[] { "owner@example.lk" }, "Backup", "<p>x</p>", "backup:2026-11-26"));

        var row = svc.Due().First(r => r.Kind == EmailKinds.Backup);
        for (var i = 1; i < EmailService.MaxAttempts; i++)
        {
            Assert.False(svc.MarkFailed(row, "No internet"));
            row.Attempts = i;
        }
        Assert.True(svc.MarkFailed(row, "No internet"));
        Assert.Equal("FAILED", Outbox(x).Single(r => r.Id == row.Id).Status);

        svc.Retry(row.Id);
        Assert.Contains(svc.Due(50), r => r.Id == row.Id);
        svc.MarkSent(row);
        Assert.Equal("SENT", Outbox(x).Single(r => r.Id == row.Id).Status);
    }
}
