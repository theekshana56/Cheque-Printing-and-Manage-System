using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Cheque.Core;

// ===== Emails the program can send =====

public static class EmailKinds
{
    public const string PaymentAdvice = "PAYMENT_ADVICE";   // to the payee, when their cheque is printed
    public const string Reminder = "REMINDER";              // payments coming up, to the office
    public const string Alert = "ALERT";                    // risky actions, to the office
    public const string DailySummary = "DAILY_SUMMARY";     // each evening, with the daily report PDF
    public const string Backup = "BACKUP";                  // no recent backup, or an automatic backup failed
    public const string Test = "TEST";

    public static readonly string[] Choosable = { PaymentAdvice, Reminder, Alert, DailySummary, Backup };

    public static string Label(string kind) => kind switch
    {
        PaymentAdvice => "Payment advice",
        Reminder => "Payment reminder",
        Alert => "Security alert",
        DailySummary => "Daily summary",
        Backup => "Backup warning",
        Test => "Test email",
        _ => kind
    };
}

public static class EmailProviders
{
    public const string Microsoft = "MICROSOFT";   // Microsoft 365 / Outlook: sign in with Microsoft (no password stored)
    public const string Smtp = "SMTP";             // any other mail server
}

public class EmailSettings
{
    public string Provider { get; set; } = EmailProviders.Microsoft;

    // Microsoft 365 / Outlook
    public string? MicrosoftClientId { get; set; }
    public string MicrosoftTenant { get; set; } = "common";
    public string? MicrosoftAccount { get; set; }        // the mailbox that signed in, e.g. accounts@company.lk

    // Other mail server
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public bool SmtpSsl { get; set; } = true;
    public string? SmtpUser { get; set; }
    public bool HasSmtpPassword { get; set; }
    public string? FromAddress { get; set; }
    public string FromName { get; set; } = "Cheque System";

    // Who gets the office emails (reminders, alerts, summary, backup) and which emails are on
    public List<string> Recipients { get; set; } = new();
    public HashSet<string> Enabled { get; set; } = new();
    public TimeSpan SummaryTime { get; set; } = new(18, 0, 0);
    public int ReminderDays { get; set; } = 3;           // payment reminders: this many days before the due date

    public bool IsOn(string kind) => Enabled.Contains(kind);

    public bool Connected => Provider == EmailProviders.Microsoft
        ? !string.IsNullOrWhiteSpace(MicrosoftClientId) && !string.IsNullOrWhiteSpace(MicrosoftAccount)
        : !string.IsNullOrWhiteSpace(SmtpHost) && !string.IsNullOrWhiteSpace(FromAddress);

    public string SenderText => Provider == EmailProviders.Microsoft
        ? MicrosoftAccount ?? "not signed in"
        : FromAddress ?? "not set";
}

public static class EmailRules
{
    private static readonly Regex Address = new(@"^[^@\s,;<>]+@[^@\s,;<>]+\.[^@\s,;<>]{2,}$", RegexOptions.Compiled);

    public static bool IsAddress(string? text)
        => !string.IsNullOrWhiteSpace(text) && text.Trim().Length <= 200 && Address.IsMatch(text.Trim());

    // "a@x.lk, b@x.lk; c@x.lk" -> the good ones (lower case, no repeats) and the ones that are not addresses
    public static (List<string> Good, List<string> Bad) ParseList(string? text)
    {
        var good = new List<string>();
        var bad = new List<string>();
        foreach (var part in (text ?? "").Split(new[] { ',', ';', '\n', '\r', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var a = part.Trim().ToLowerInvariant();
            if (!IsAddress(a)) bad.Add(part.Trim());
            else if (!good.Contains(a)) good.Add(a);
        }
        return (good, bad);
    }
}

// A coloured label at the top of an email ("Due in 3 days", "Security alert")
public record EmailBadge(string Text, string Back, string Fore)
{
    public static readonly EmailBadge Info = new("", "#EAF2FB", "#0F4C81");
    public EmailBadge With(string text) => this with { Text = text };
}

// What goes into one email. EmailLayout turns it into HTML.
public class EmailContent
{
    public string Company { get; init; } = "Cheque System";
    public string Preheader { get; init; } = "";                 // the grey preview line in the inbox list
    public EmailBadge? Badge { get; init; }
    public string Heading { get; init; } = "";
    public string? Greeting { get; init; }
    public string Intro { get; init; } = "";
    public (string Label, string Value)? Highlight { get; init; }
    public IReadOnlyList<(string Label, string Value)> Rows { get; init; } = Array.Empty<(string, string)>();
    public string? ListTitle { get; init; }
    public IReadOnlyList<string> List { get; init; } = Array.Empty<string>();
    public string? Note { get; init; }
}

// A clean, professional email: one white card with a thin blue top line, the company name above it,
// a coloured label, a clear heading, the key figure large, the details in a neat table and a short note.
// Built with tables and inline styles only, so it looks the same in Outlook, Gmail and on phones.
// Everything is HTML-encoded, so names like "A & B <Pvt> Ltd" are always safe.
public static class EmailLayout
{
    private const string Font = "'Segoe UI',Roboto,Helvetica,Arial,sans-serif";
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    public static string Render(EmailContent c)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">")
          .Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
          .Append("<meta name=\"x-apple-disable-message-reformatting\">")
          .Append($"<title>{E(c.Heading)}</title></head>")
          .Append("<body style=\"margin:0;padding:0;background-color:#F2F4F7;\">");

        // Inbox preview text (hidden in the email itself)
        sb.Append($"<div style=\"display:none;max-height:0;overflow:hidden;opacity:0;color:#F2F4F7;font-size:1px;line-height:1px;\">{E(c.Preheader)}</div>");

        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" bgcolor=\"#F2F4F7\" style=\"background-color:#F2F4F7;\">")
          .Append("<tr><td align=\"center\" style=\"padding:32px 12px;\">")
          .Append("<table role=\"presentation\" width=\"600\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:100%;max-width:600px;\">");

        // Company name above the card
        sb.Append($"<tr><td style=\"padding:0 4px 14px 4px;font-family:{Font};font-size:12px;font-weight:700;letter-spacing:1px;color:#0F4C81;\">{E(c.Company.ToUpperInvariant())}</td></tr>");

        // The card
        sb.Append("<tr><td bgcolor=\"#FFFFFF\" style=\"background-color:#FFFFFF;border:1px solid #E4E7EC;border-top:4px solid #0F4C81;border-radius:8px;\">")
          .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\">");

        if (c.Badge is { Text.Length: > 0 } b)
            sb.Append($"<tr><td style=\"padding:28px 32px 0 32px;\"><span style=\"display:inline-block;padding:4px 12px;border-radius:12px;background-color:{b.Back};color:{b.Fore};font-family:{Font};font-size:12px;font-weight:600;\">{E(b.Text)}</span></td></tr>");

        sb.Append($"<tr><td style=\"padding:{(c.Badge is { Text.Length: > 0 } ? 14 : 30)}px 32px 0 32px;font-family:{Font};font-size:22px;line-height:30px;font-weight:600;color:#101828;\">{E(c.Heading)}</td></tr>");

        if (!string.IsNullOrWhiteSpace(c.Greeting))
            sb.Append($"<tr><td style=\"padding:20px 32px 0 32px;font-family:{Font};font-size:15px;line-height:24px;color:#344054;\">{E(c.Greeting)}</td></tr>");

        sb.Append($"<tr><td style=\"padding:{(string.IsNullOrWhiteSpace(c.Greeting) ? 14 : 8)}px 32px 0 32px;font-family:{Font};font-size:15px;line-height:24px;color:#475467;\">{E(c.Intro)}</td></tr>");

        // The key figure, large
        if (c.Highlight is { } highlight)
        {
            var (hLabel, hValue) = highlight;
            sb.Append("<tr><td style=\"padding:24px 32px 0 32px;\">")
              .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" bgcolor=\"#F9FAFB\" style=\"background-color:#F9FAFB;border:1px solid #EAECF0;border-radius:8px;\">")
              .Append($"<tr><td style=\"padding:16px 20px;\"><div style=\"font-family:{Font};font-size:12px;font-weight:600;letter-spacing:.6px;color:#667085;\">{E(hLabel.ToUpperInvariant())}</div>")
              .Append($"<div style=\"font-family:{Font};font-size:28px;line-height:36px;font-weight:700;color:#101828;padding-top:2px;\">{E(hValue)}</div></td></tr>")
              .Append("</table></td></tr>");
        }

        // The details
        if (c.Rows.Count > 0)
        {
            sb.Append("<tr><td style=\"padding:20px 32px 0 32px;\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\">");
            for (var i = 0; i < c.Rows.Count; i++)
            {
                var (label, value) = c.Rows[i];
                var line = i == c.Rows.Count - 1 ? "" : "border-bottom:1px solid #F2F4F7;";
                sb.Append($"<tr><td style=\"padding:11px 0;{line}font-family:{Font};font-size:14px;color:#667085;width:40%;vertical-align:top;\">{E(label)}</td>")
                  .Append($"<td align=\"right\" style=\"padding:11px 0;{line}font-family:{Font};font-size:14px;font-weight:600;color:#101828;vertical-align:top;\">{E(value)}</td></tr>");
            }
            sb.Append("</table></td></tr>");
        }

        // A list (e.g. what is due next)
        if (c.List.Count > 0)
        {
            if (!string.IsNullOrWhiteSpace(c.ListTitle))
                sb.Append($"<tr><td style=\"padding:24px 32px 6px 32px;font-family:{Font};font-size:13px;font-weight:600;letter-spacing:.4px;color:#344054;\">{E(c.ListTitle!.ToUpperInvariant())}</td></tr>");
            sb.Append("<tr><td style=\"padding:0 32px;\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\">");
            foreach (var item in c.List)
                sb.Append($"<tr><td style=\"padding:9px 0;border-bottom:1px solid #F2F4F7;font-family:{Font};font-size:14px;line-height:20px;color:#344054;\">{E(item)}</td></tr>");
            sb.Append("</table></td></tr>");
        }

        // What to do next
        if (!string.IsNullOrWhiteSpace(c.Note))
            sb.Append("<tr><td style=\"padding:24px 32px 0 32px;\">")
              .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" bgcolor=\"#F5F8FC\" style=\"background-color:#F5F8FC;border-left:3px solid #0F4C81;\">")
              .Append($"<tr><td style=\"padding:12px 16px;font-family:{Font};font-size:14px;line-height:21px;color:#344054;\">{E(c.Note)}</td></tr>")
              .Append("</table></td></tr>");

        sb.Append("<tr><td style=\"padding:32px 0 0 0;font-size:0;line-height:0;\">&nbsp;</td></tr>")
          .Append("</table></td></tr>");

        // Footer
        sb.Append($"<tr><td style=\"padding:20px 4px 0 4px;font-family:{Font};font-size:12px;line-height:18px;color:#98A2B3;\">")
          .Append($"This is an automated message from the Cheque System of {E(c.Company)}. Please do not reply to this email.<br>")
          .Append($"Sent {E(DateTime.Now.ToString("d MMMM yyyy, HH:mm", En))}</td></tr>");

        sb.Append("</table></td></tr></table></body></html>");
        return sb.ToString();
    }
}

// The wording of each email
public static class EmailTemplates
{
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    private static readonly EmailBadge Blue = new("", "#EAF2FB", "#0F4C81");
    private static readonly EmailBadge Green = new("", "#DCFAE6", "#067647");
    private static readonly EmailBadge Amber = new("", "#FEF0C7", "#B54708");
    private static readonly EmailBadge Red = new("", "#FEE4E2", "#B42318");

    private static string Amount(long cents) => $"{Money.Currency} {Money.Format(cents)}";
    private static string LongDay(DateTime d) => d.ToString("dddd, d MMMM yyyy", En);

    public static (string Subject, string Html) PaymentAdvice(string company, string payee, string number,
                                                               long cents, string? chequeDate, string bankName)
    {
        var date = CalendarRules.ParseDay(chequeDate) is DateTime d ? d.ToString("d MMMM yyyy", En) : chequeDate ?? "";
        var html = EmailLayout.Render(new EmailContent
        {
            Company = company,
            Preheader = $"Cheque No. {number} for {Amount(cents)}, dated {date}.",
            Badge = Blue.With("Payment advice"),
            Heading = "A cheque has been issued to you",
            Greeting = $"Dear {payee},",
            Intro = $"{company} has prepared a cheque in your name. Please find the details below.",
            Highlight = ("Amount", Amount(cents)),
            Rows = new List<(string, string)> { ("Cheque number", number), ("Cheque date", date), ("Drawn on", bankName) },
            Note = $"If you have any questions about this payment, please contact {company}."
        });
        return ($"Cheque No. {number} for {Amount(cents)} from {company}", html);
    }

    // One payment that is due soon, to one person
    public static (string Subject, string Html) DueReminder(string company, CalendarItem i, string? personName)
    {
        var days = i.DaysLeft;
        var when = days <= 0 ? "today" : days == 1 ? "tomorrow" : $"in {days} days";
        var badge = days <= 1 ? Red.With(days <= 0 ? "Due today" : "Due tomorrow") : days <= 3 ? Amber.With($"Due in {days} days") : Blue.With($"Due in {days} days");
        var status = i.Kind == CalendarItem.Draft
            ? $"cheque {i.ChequeNumber} has been written but not printed yet"
            : "a cheque has not been written yet";

        var rows = new List<(string, string)>
        {
            ("Payee", i.PayeeName),
            ("Due date", LongDay(i.Date)),
            ("Pay from", i.BankText ?? "Any account"),
            ("Status", i.Kind == CalendarItem.Draft ? $"Cheque {i.ChequeNumber} not printed yet" : "No cheque written yet")
        };
        if (!string.IsNullOrWhiteSpace(i.Note)) rows.Add(("Note", i.Note!));

        var html = EmailLayout.Render(new EmailContent
        {
            Company = company,
            Preheader = $"{i.PayeeName} · {i.AmountText} · due {LongDay(i.Date)}",
            Badge = badge,
            Heading = $"A payment is due {when}",
            Greeting = string.IsNullOrWhiteSpace(personName) ? "Hello," : $"Dear {personName},",
            Intro = $"The payment to {i.PayeeName} is due on {LongDay(i.Date)}, and {status}.",
            Highlight = ("Amount due", i.AmountText),
            Rows = rows,
            Note = i.Kind == CalendarItem.Draft
                ? "Open Cheque System → Cheques to print it before the due date."
                : "Open Cheque System → Calendar to write the cheque. If it was paid another way, choose Skip so the reminders stop."
        });
        return ($"Payment due {when}: {i.PayeeName} – {i.AmountText}", html);
    }

    public static (string Subject, string Html) Alert(string company, string what, string who, string pc, DateTime when)
    {
        var html = EmailLayout.Render(new EmailContent
        {
            Company = company,
            Preheader = $"{what} · {who} · {when.ToString("d MMM HH:mm", En)}",
            Badge = Red.With("Security alert"),
            Heading = what,
            Intro = "This action was just recorded in the activity log of Cheque System.",
            Rows = new List<(string, string)>
            {
                ("Who", who),
                ("Computer", pc),
                ("When", when.ToString("dddd, d MMMM yyyy, HH:mm", En))
            },
            Note = "If you did not expect this, open Cheque System → Activity log to see the full details."
        });
        var subject = "Security alert: " + (what.Length > 90 ? what[..87] + "…" : what);
        return (subject, html);
    }

    public static (string Subject, string Html) DailySummary(string company, DailyReport d, IReadOnlyList<CalendarItem> dueNext,
                                                              string? logSeal = null)
    {
        var list = dueNext.Take(10).Select(i => $"{i.Date.ToString("ddd d MMM", En)}   ·   {i.PayeeName}   ·   {i.AmountText}").ToList();
        if (dueNext.Count > 10) list.Add($"and {dueNext.Count - 10} more");

        var html = EmailLayout.Render(new EmailContent
        {
            Company = company,
            Preheader = $"{d.Printed.Count} printed, {d.Voided.Count} voided, {Amount(d.PrintedCents)} paid by cheque.",
            Badge = Blue.With("Daily summary"),
            Heading = $"Summary for {LongDay(d.Date)}",
            Intro = dueNext.Count == 0
                ? "Here is what happened today. Nothing is due in the next few days."
                : "Here is what happened today, and what is due next.",
            Highlight = ("Paid by cheque today", Amount(d.PrintedCents)),
            Rows = new List<(string, string)>
            {
                ("Cheques printed", d.Printed.Count.ToString(En)),
                ("Cheques voided", d.Voided.Count.ToString(En)),
                ("New drafts", d.DraftsCreated.ToString(En)),
                ("Flagged for checking", d.Flags.Count.ToString(En)),
                ("Activity log seal", logSeal ?? "not available")
            },
            ListTitle = dueNext.Count == 0 ? null : "Due next",
            List = list,
            Note = "The full daily report is attached as a PDF. Keep these emails: the activity log seal lets you prove later " +
                   "that the log was not changed (Activity log \u2192 Check the seal)."
        });
        return ($"Daily summary {d.Date.ToString("d MMM yyyy", En)}: {d.Printed.Count} printed, {d.Voided.Count} voided", html);
    }

    public static (string Subject, string Html) Backup(string company, string problem)
    {
        var html = EmailLayout.Render(new EmailContent
        {
            Company = company,
            Preheader = problem,
            Badge = Amber.With("Backup"),
            Heading = "Please make a backup",
            Intro = problem,
            Note = "Open Cheque System → Backup and back up to a USB drive or another computer."
        });
        return ("Backup needed: " + (problem.Length > 80 ? problem[..77] + "…" : problem), html);
    }

    public static (string Subject, string Html) Test(string company, string sender)
    {
        var html = EmailLayout.Render(new EmailContent
        {
            Company = company,
            Preheader = "Cheque System can now send emails.",
            Badge = Green.With("Test"),
            Heading = "Email is working",
            Intro = $"This test was sent from {sender}. Cheque System can now send emails.",
            Note = "You can turn each kind of email on or off in Settings → Email."
        });
        return ("Test email from Cheque System", html);
    }
}
