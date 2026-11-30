using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Cheque.Core;
using Cheque.Data;
using Cheque.Security;
using Cheque.Mac.Reports;
using Microsoft.Identity.Client;

namespace Cheque.Mac;

// Email, the same as the Windows version: Microsoft 365 (signed in through the web browser) or any other mail server.
// The settings, the outbox and the sign-in are kept in the company file, so either computer can send.

public record EmailEnvelope(IReadOnlyList<string> To, string Subject, string Html, string? AttachmentName = null, byte[]? Attachment = null);

// Microsoft says the sign-in has expired or was withdrawn: the Admin must sign in again in Settings → Email
public class EmailSignInNeededException : Exception
{
    public EmailSignInNeededException()
        : base("The Microsoft sign-in for email has expired. Open Settings → Email and click “Sign in with Microsoft”.") { }
}

// Microsoft 365 / Outlook: signs in with Microsoft (the password is never seen or stored by this program)
// and sends through Microsoft Graph. Works after Microsoft turns off password sign-in for SMTP.
public static class MicrosoftMail
{
    private static readonly string[] Scopes = { "https://graph.microsoft.com/Mail.Send", "https://graph.microsoft.com/User.Read" };
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };

    private static IPublicClientApplication Build(EmailSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.MicrosoftClientId))
            throw new InvalidOperationException("Enter the Application (client) ID first.");
        var tenant = string.IsNullOrWhiteSpace(s.MicrosoftTenant) ? "common" : s.MicrosoftTenant.Trim();

        var app = PublicClientApplicationBuilder.Create(s.MicrosoftClientId.Trim())
            .WithAuthority($"https://login.microsoftonline.com/{tenant}")
            .WithRedirectUri("http://localhost")
            .Build();

        // The sign-in is kept inside the encrypted database, not in a file on the computer
        app.UserTokenCache.SetBeforeAccess(args =>
        {
            var data = Db.Email().TokenCache();
            if (data != null) args.TokenCache.DeserializeMsalV3(data, shouldClearExistingCache: true);
        });
        app.UserTokenCache.SetAfterAccess(args =>
        {
            if (args.HasStateChanged) Db.Email().SaveTokenCache(args.TokenCache.SerializeMsalV3());
        });
        return app;
    }

    // Opens the Microsoft sign-in page in the web browser. Returns the mailbox that signed in.
    public static async Task<string> SignInAsync(EmailSettings s, CancellationToken ct)
    {
        var app = Build(s);
        var result = await app.AcquireTokenInteractive(Scopes)
            .WithPrompt(Prompt.SelectAccount)
            .WithUseEmbeddedWebView(false)
            .WithSystemWebViewOptions(new SystemWebViewOptions
            {
                HtmlMessageSuccess = "<html><body style='font-family:-apple-system,Segoe UI,Arial;padding:40px'><h2>Signed in</h2>" +
                                     "<p>Cheque System can now send emails. You can close this tab and go back to the program.</p></body></html>"
            })
            .ExecuteAsync(ct);
        return result.Account.Username;
    }

    public static async Task SignOutAsync(EmailSettings s)
    {
        var app = Build(s);
        foreach (var a in await app.GetAccountsAsync()) await app.RemoveAsync(a);
    }

    public static async Task SendAsync(EmailSettings s, EmailEnvelope m, CancellationToken ct)
    {
        var app = Build(s);
        var account = (await app.GetAccountsAsync()).FirstOrDefault() ?? throw new EmailSignInNeededException();

        AuthenticationResult token;
        try { token = await app.AcquireTokenSilent(Scopes, account).ExecuteAsync(ct); }
        catch (MsalUiRequiredException) { throw new EmailSignInNeededException(); }

        var message = new Dictionary<string, object?>
        {
            ["subject"] = m.Subject,
            ["body"] = new Dictionary<string, object?> { ["contentType"] = "HTML", ["content"] = m.Html },
            ["toRecipients"] = m.To.Select(a => new Dictionary<string, object?>
            {
                ["emailAddress"] = new Dictionary<string, object?> { ["address"] = a }
            }).ToList()
        };
        if (m.Attachment != null)
            message["attachments"] = new List<Dictionary<string, object?>>
            {
                new()
                {
                    ["@odata.type"] = "#microsoft.graph.fileAttachment",
                    ["name"] = m.AttachmentName ?? "attachment.pdf",
                    ["contentType"] = "application/pdf",
                    ["contentBytes"] = Convert.ToBase64String(m.Attachment)
                }
            };

        var json = JsonSerializer.Serialize(new Dictionary<string, object?> { ["message"] = message, ["saveToSentItems"] = true });
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://graph.microsoft.com/v1.0/me/sendMail")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);

        using var response = await Http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return;

        var body = await response.Content.ReadAsStringAsync(ct);
        string? text = null;
        try { text = JsonDocument.Parse(body).RootElement.GetProperty("error").GetProperty("message").GetString(); }
        catch { /* not the usual error shape */ }
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new EmailSignInNeededException();
        throw new InvalidOperationException($"Microsoft refused the email ({(int)response.StatusCode}): {text ?? response.ReasonPhrase}");
    }
}

// Any other mail server (company mail server, web host, Gmail with an app password)
public static class SmtpMail
{
    public static async Task SendAsync(EmailSettings s, string? password, EmailEnvelope m, CancellationToken ct)
    {
        using var client = new SmtpClient(s.SmtpHost, s.SmtpPort)
        {
            EnableSsl = s.SmtpSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            Timeout = 60_000
        };
        if (!string.IsNullOrWhiteSpace(s.SmtpUser)) client.Credentials = new NetworkCredential(s.SmtpUser, password ?? "");

        using var message = new MailMessage
        {
            From = new MailAddress(s.FromAddress!, s.FromName),
            Subject = m.Subject,
            Body = m.Html,
            IsBodyHtml = true,
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8
        };
        foreach (var to in m.To) message.To.Add(to);
        if (m.Attachment != null)
            message.Attachments.Add(new Attachment(new MemoryStream(m.Attachment), m.AttachmentName ?? "attachment.pdf", "application/pdf"));

        await client.SendMailAsync(message, ct);
    }
}

// Sends what is waiting in the outbox, in the background, while someone is signed in
public static class EmailSender
{
    private static bool _busy;
    private static bool _toldSignIn;

    public static Task SendAsync(EmailSettings s, EmailEnvelope m, CancellationToken ct = default)
        => s.Provider == EmailProviders.Microsoft
            ? MicrosoftMail.SendAsync(s, m, ct)
            : SmtpMail.SendAsync(s, Db.Email().SmtpPassword(), m, ct);

    public static async Task SendDueAsync()
    {
        if (_busy || Session.MasterKey == null) return;
        _busy = true;
        try
        {
            var (settings, rows) = await Task.Run(() =>
            {
                var svc = Db.Email();
                return (svc.Load(), svc.Due(10));
            });
            if (rows.Count == 0 || !settings.Connected) return;

            foreach (var row in rows)
            {
                try
                {
                    await SendAsync(settings, new EmailEnvelope(row.To, row.Subject, row.BodyHtml, row.AttachmentName, row.Attachment));
                    await Task.Run(() => Db.Email().MarkSent(row));
                    _toldSignIn = false;
                }
                catch (EmailSignInNeededException ex)
                {
                    TellSignIn(ex.Message);
                    break;                                   // the rest wait until someone signs in again
                }
                catch (Exception ex)
                {
                    var message = ex.InnerException?.Message is { Length: > 0 } inner ? $"{ex.Message} ({inner})" : ex.Message;
                    var gaveUp = await Task.Run(() => Db.Email().MarkFailed(row, message));
                    if (gaveUp)
                        await Task.Run(() => Db.Notifications().Add(NotificationKinds.System, "email|failed|" + row.Id,
                            "An email could not be sent", $"{row.KindText} to {row.ToText}: {message} See Settings → Email."));
                }
            }
        }
        catch { /* email must never get in the way of work */ }
        finally { _busy = false; }
    }

    private static void TellSignIn(string text)
    {
        if (_toldSignIn) return;
        _toldSignIn = true;
        _ = Task.Run(() =>
        {
            try
            {
                Db.Notifications().Add(NotificationKinds.System, "email|signin|" + DateTime.Today.ToString("yyyy-MM-dd"),
                                          "Email: sign in to Microsoft again", text + " Emails wait in the outbox until then.");
            }
            catch { }
        });
    }
}

// Who gets payment reminders: every Admin and accountant with an email in their profile, plus the office addresses
public static class EmailPeople
{
    public static List<EmailPerson> Everyone(EmailSettings s)
    {
        var people = new List<EmailPerson>();
        var profiles = Db.Profiles().All();
        foreach (var u in Accounts.ListForSignIn())
            if (profiles.TryGetValue(u.Name, out var p) && EmailRules.IsAddress(p.Email))
                people.Add(new EmailPerson(u.DisplayName, p.Email!));
        foreach (var a in s.Recipients)
            if (!people.Any(x => string.Equals(x.Address, a, StringComparison.OrdinalIgnoreCase)))
                people.Add(new EmailPerson(null, a));
        return people;
    }

    // For the settings screen: who will get reminders, and who has no email in their profile
    public static (List<string> With, List<string> Without) Coverage()
    {
        var profiles = Db.Profiles().All();
        var with = new List<string>();
        var without = new List<string>();
        foreach (var u in Accounts.ListForSignIn())
        {
            if (profiles.TryGetValue(u.Name, out var p) && EmailRules.IsAddress(p.Email)) with.Add($"{u.DisplayName} ({p.Email})");
            else without.Add(u.DisplayName);
        }
        return (with, without);
    }

    // Called with the payment check (every 30 minutes, and after each sign-in)
    public static int QueueDueReminders()
    {
        var svc = Db.Email();
        var s = svc.Load();
        if (!s.Connected || !s.IsOn(EmailKinds.Reminder)) return 0;
        var items = Db.Calendar().Items(DateTime.Today, DateTime.Today.AddDays(s.ReminderDays));
        return svc.QueueDueReminders(items, Everyone(s));
    }
}

// The daily summary and the "no recent backup" warning, checked every few minutes
public static class EmailJobs
{
    private static bool _busy;

    public static async Task CheckDailyAsync()
    {
        if (_busy || Session.MasterKey == null) return;
        _busy = true;
        try
        {
            var today = DateTime.Today;
            var (settings, summaryDone, lastBackup) = await Task.Run(() =>
            {
                var svc = Db.Email();
                DateTime? last;
                using (var c = Db.Open()) last = BackupService.LastBackupUtc(c);
                return (svc.Load(), svc.HasKey(EmailService.SummaryKey(today)), last);
            });
            if (!settings.Connected) return;

            if (settings.IsOn(EmailKinds.Backup) &&
                (lastBackup == null || DateTime.UtcNow - lastBackup.Value > TimeSpan.FromDays(7)))
            {
                var text = lastBackup == null
                    ? "No backup has been made yet."
                    : $"The last backup was made {(int)(DateTime.UtcNow - lastBackup.Value).TotalDays} days ago.";
                await Task.Run(() => Db.Email().QueueBackupWarning(text, "backup:" + today.ToString("yyyy-MM-dd")));
            }

            if (settings.IsOn(EmailKinds.DailySummary) && !summaryDone && DateTime.Now.TimeOfDay >= settings.SummaryTime)
            {
                var (report, dueNext, company) = await Task.Run(() =>
                {
                    var s = Db.Settings();
                    var facts = new ReportService(Db.Open).LoadFacts();
                    var d = DailyReport.Build(facts, today, ReportRules.Find(facts, s.LoadFlagOptions()));
                    var due = Db.Calendar().DueSoon(today);
                    return (d, due, s.CompanyName());
                });

                byte[]? pdf = null;
                try
                {
                    var path = Path.Combine(Path.GetTempPath(), $"cheque-daily-{Guid.NewGuid():N}.pdf");
                    ReportPdf.Daily(path, company, Session.DisplayName, report);
                    pdf = await File.ReadAllBytesAsync(path);
                    File.Delete(path);
                }
                catch { /* the summary goes without the PDF */ }

                var seal = await Task.Run(() =>
                {
                    try
                    {
                        var s = new LogSealService(Db.Open).Get();
                        return $"{s.Code}  ({s.Entries:N0} entries{(s.Ok ? "" : ", CHECK FAILED")})";
                    }
                    catch { return null; }
                });
                await Task.Run(() => Db.Email().QueueDailySummary(report, dueNext, pdf, seal));
                _ = EmailSender.SendDueAsync();
            }
        }
        catch { /* tried again in a few minutes */ }
        finally { _busy = false; }
    }
}
