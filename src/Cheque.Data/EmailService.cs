using System.Data;
using System.Globalization;
using Cheque.Core;
using Cheque.Security;
using Dapper;

namespace Cheque.Data;

// Someone who gets payment reminders: an Admin or accountant (with the email in their profile), or an office address
public record EmailPerson(string? Name, string Address);

// One line in the email outbox
public class OutboxRow
{
    public long Id { get; set; }
    public string Kind { get; set; } = "";
    public string ToList { get; set; } = "";
    public string Subject { get; set; } = "";
    public string BodyHtml { get; set; } = "";
    public string? AttachmentName { get; set; }
    public byte[]? Attachment { get; set; }
    public string Status { get; set; } = "QUEUED";
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public string CreatedAt { get; set; } = "";
    public string? SentAt { get; set; }

    // Used by the screens only
    public List<string> To => ToList.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
    public string KindText => EmailKinds.Label(Kind);
    public string StatusText => Status switch { "SENT" => "Sent", "FAILED" => "Not sent", _ => Attempts == 0 ? "Waiting" : "Trying again" };
    public string WhenText => (DateTime.TryParse(SentAt ?? CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d)
                                ? d.ToLocalTime() : DateTime.MinValue).ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture);
    public string ToText => ToList.Replace(";", ", ");
    public bool CanRetry => Status == "FAILED";
}

// Email settings, the outbox, and the moments that put an email in it.
// The SMTP password and the Microsoft sign-in are kept encrypted with the database key.
public class EmailService
{
    public const int MaxAttempts = 5;
    private const string Dot = " · ";

    private readonly Func<IDbConnection> _open;
    private readonly string _user;
    private readonly FieldCipher? _cipher;

    public EmailService(Func<IDbConnection> open, string user, byte[]? masterKey = null)
        : this(open, user, masterKey == null ? (FieldCipher?)null : FieldCipher.FromMaster(masterKey)) { }

    // On a PC connected to the shared server: only the value key is here, never the database key
    public EmailService(Func<IDbConnection> open, string user, FieldCipher? cipher)
    {
        _open = open;
        _user = user;
        _cipher = cipher;
    }

    // ===== Settings =====

    public EmailSettings Load()
    {
        using var conn = _open();
        return LoadSettings(conn, null);
    }

    internal static EmailSettings LoadSettings(IDbConnection conn, IDbTransaction? tx)
    {
        var d = conn.Query<(string Key, string Value)>(
            "SELECT setting_key, setting_value FROM app_setting WHERE setting_key LIKE 'email.%'", transaction: tx)
            .ToDictionary(x => x.Key, x => x.Value);
        string? S(string k) => d.TryGetValue("email." + k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

        var s = new EmailSettings
        {
            Provider = S("provider") == EmailProviders.Smtp ? EmailProviders.Smtp : EmailProviders.Microsoft,
            MicrosoftClientId = S("ms_client_id"),
            MicrosoftTenant = S("ms_tenant") ?? "common",
            MicrosoftAccount = S("ms_account"),
            SmtpHost = S("smtp_host"),
            SmtpPort = int.TryParse(S("smtp_port"), out var port) ? port : 587,
            SmtpSsl = S("smtp_ssl") != "0",
            SmtpUser = S("smtp_user"),
            HasSmtpPassword = S("smtp_password") != null,
            FromAddress = S("from"),
            FromName = S("from_name") ?? "Cheque System",
            Recipients = (S("recipients") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList(),
            Enabled = (S("kinds") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet()
        };
        if (TimeSpan.TryParseExact(S("summary_time"), @"hh\:mm", CultureInfo.InvariantCulture, out var t)) s.SummaryTime = t;
        if (int.TryParse(S("reminder_days"), out var days) && days is >= 1 and <= 14) s.ReminderDays = days;
        return s;
    }

    // smtpPassword: null keeps the saved one, "" removes it
    public void Save(EmailSettings s, string? smtpPassword = null)
    {
        var (recipients, bad) = EmailRules.ParseList(string.Join(";", s.Recipients));
        if (bad.Count > 0) throw new ArgumentException($"This does not look like an email address: {bad[0]}");
        if (s.Provider == EmailProviders.Smtp)
        {
            if (string.IsNullOrWhiteSpace(s.SmtpHost)) throw new ArgumentException("Enter the mail server, for example smtp.office365.com.");
            if (s.SmtpPort is < 1 or > 65535) throw new ArgumentException("The port must be a number such as 587.");
            if (!EmailRules.IsAddress(s.FromAddress)) throw new ArgumentException("Enter the address the emails are sent from.");
        }
        var needsOffice = s.Enabled.Any(k => k is EmailKinds.Alert or EmailKinds.DailySummary or EmailKinds.Backup);
        if (s.ReminderDays is < 1 or > 14) throw new ArgumentException("Reminders can be sent 1 to 14 days before the due date.");
        if (needsOffice && recipients.Count == 0)
        {
            using var check = _open();
            if (AdminEmail(check, null) == null)
                throw new ArgumentException("Enter at least one address to receive security alerts, the daily summary and backup warnings " +
                                            "(or add an email to the Admin's profile).");
        }
        if (smtpPassword is { Length: > 0 } && _cipher == null) throw new InvalidOperationException("Please sign in again.");

        var values = new Dictionary<string, string?>
        {
            ["provider"] = s.Provider,
            ["ms_client_id"] = s.MicrosoftClientId?.Trim(),
            ["ms_tenant"] = string.IsNullOrWhiteSpace(s.MicrosoftTenant) ? "common" : s.MicrosoftTenant.Trim(),
            ["smtp_host"] = s.SmtpHost?.Trim(),
            ["smtp_port"] = s.SmtpPort.ToString(CultureInfo.InvariantCulture),
            ["smtp_ssl"] = s.SmtpSsl ? "1" : "0",
            ["smtp_user"] = s.SmtpUser?.Trim(),
            ["from"] = s.FromAddress?.Trim().ToLowerInvariant(),
            ["from_name"] = string.IsNullOrWhiteSpace(s.FromName) ? "Cheque System" : s.FromName.Trim(),
            ["recipients"] = string.Join(";", recipients),
            ["kinds"] = string.Join(",", EmailKinds.Choosable.Where(s.Enabled.Contains)),
            ["summary_time"] = s.SummaryTime.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
            ["reminder_days"] = s.ReminderDays.ToString(CultureInfo.InvariantCulture)
        };
        if (smtpPassword != null)
            values["smtp_password"] = smtpPassword.Length == 0 ? null : _cipher!.Protect(smtpPassword);

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        var before = LoadSettings(conn, tx);
        var beforeOffice = OfficeRecipients(conn, tx, before);
        foreach (var (k, v) in values) Put(conn, tx, "email." + k, v);

        var on = EmailKinds.Choosable.Where(s.Enabled.Contains).Select(k => EmailKinds.Label(k).ToLowerInvariant()).ToList();
        new AuditWriter(conn).Write(_user, "EMAIL_SETTINGS_CHANGED",
            $"{(s.Provider == EmailProviders.Smtp ? "Mail server " + s.SmtpHost : "Microsoft 365 / Outlook")}" +
            $"{Dot}to {(recipients.Count == 0 ? "nobody" : string.Join(", ", recipients))}" +
            $"{Dot}on: {(on.Count == 0 ? "none" : string.Join(", ", on))}" +
            (smtpPassword == null ? "" : $"{Dot}password {(smtpPassword.Length == 0 ? "removed" : "changed")}"), tx);

        // Whoever received the alerts before also hears about the change, so alerts cannot be redirected quietly
        if (before.Connected && before.IsOn(EmailKinds.Alert))
        {
            var after = OfficeRecipients(conn, tx, LoadSettings(conn, tx));
            var dropped = beforeOffice.Where(a => !after.Contains(a)).ToList();
            if (dropped.Count > 0)
            {
                var (subject, html) = EmailTemplates.Alert(Company(conn, tx),
                    "Changed the email settings (you no longer receive these emails)", _user, Environment.MachineName, DateTime.Now);
                Queue(conn, tx, EmailKinds.Alert, dropped, subject, html);
            }
        }
        tx.Commit();
    }

    public string? SmtpPassword()
    {
        if (_cipher == null) return null;
        using var conn = _open();
        var stored = Get(conn, "email.smtp_password");
        return stored == null ? null : _cipher.Unprotect(stored);
    }

    // The Microsoft sign-in (refresh token), kept encrypted. Null when nobody signed in.
    public byte[]? TokenCache()
    {
        if (_cipher == null) return null;
        using var conn = _open();
        var stored = Get(conn, "email.ms_cache");
        if (stored == null) return null;
        try { return Convert.FromBase64String(_cipher.Unprotect(stored)); }
        catch { return null; }
    }

    public void SaveTokenCache(byte[] data)
    {
        if (_cipher == null) return;
        using var conn = _open();
        Put(conn, null, "email.ms_cache", _cipher.Protect(Convert.ToBase64String(data)));
    }

    // After "Sign in with Microsoft" (account) or "Sign out" (null)
    public void SetMicrosoftAccount(string? account)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        Put(conn, tx, "email.ms_account", account);
        if (account == null) Put(conn, tx, "email.ms_cache", null);
        new AuditWriter(conn).Write(_user, account == null ? "EMAIL_ACCOUNT_DISCONNECTED" : "EMAIL_ACCOUNT_CONNECTED",
                                    account ?? "Microsoft 365 / Outlook", tx);
        tx.Commit();
    }

    // ===== The outbox =====

    public static bool Queue(IDbConnection conn, IDbTransaction? tx, string kind, IEnumerable<string> to, string subject,
                             string html, string? key = null, string? attachmentName = null, byte[]? attachment = null)
    {
        var list = to.Where(EmailRules.IsAddress).Select(a => a.Trim().ToLowerInvariant()).Distinct().ToList();
        if (list.Count == 0) return false;
        var now = Now();
        return conn.Execute(
            @"INSERT OR IGNORE INTO email_outbox (kind, dedupe_key, to_list, subject, body_html, attachment_name, attachment,
                                                  status, attempts, next_try_at, created_at)
              VALUES (@kind, @key, @to, @subject, @html, @attachmentName, @attachment, 'QUEUED', 0, @now, @now)",
            new { kind, key, to = string.Join(";", list), subject, html, attachmentName, attachment, now }, tx) > 0;
    }

    public bool Queue(string kind, IEnumerable<string> to, string subject, string html, string? key = null,
                      string? attachmentName = null, byte[]? attachment = null)
    {
        using var conn = _open();
        return Queue(conn, null, kind, to, subject, html, key, attachmentName, attachment);
    }

    public bool HasKey(string key)
    {
        using var conn = _open();
        return conn.ExecuteScalar<int>("SELECT COUNT(*) FROM email_outbox WHERE dedupe_key = @key", new { key }) > 0;
    }

    // Emails ready to send now (new ones, and ones whose retry time has come)
    public List<OutboxRow> Due(int max = 10)
    {
        using var conn = _open();
        return conn.Query<OutboxRow>(
            Select + " WHERE status = 'QUEUED' AND next_try_at <= @now ORDER BY id LIMIT @max",
            new { now = Now(), max }).ToList();
    }

    public List<OutboxRow> Recent(int max = 100)
    {
        using var conn = _open();
        return conn.Query<OutboxRow>(
            @"SELECT id AS Id, kind AS Kind, to_list AS ToList, subject AS Subject, '' AS BodyHtml,
                     attachment_name AS AttachmentName, status AS Status, attempts AS Attempts, last_error AS LastError,
                     created_at AS CreatedAt, sent_at AS SentAt
              FROM email_outbox ORDER BY id DESC LIMIT @max", new { max }).ToList();
    }

    public void MarkSent(OutboxRow r)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        conn.Execute("UPDATE email_outbox SET status = 'SENT', sent_at = @now, attempts = attempts + 1, last_error = NULL WHERE id = @Id",
                     new { now = Now(), r.Id }, tx);
        new AuditWriter(conn).Write(_user, "EMAIL_SENT", $"{EmailKinds.Label(r.Kind)} to {r.ToText}{Dot}{r.Subject}", tx);
        tx.Commit();
    }

    // Tries again later (1, 5, 15, 60 minutes), and gives up after MaxAttempts. Returns true when it gave up.
    public bool MarkFailed(OutboxRow r, string error)
    {
        error = error.Length > 400 ? error[..400] : error;
        var attempts = r.Attempts + 1;
        var final = attempts >= MaxAttempts;
        var wait = attempts switch { 1 => 1, 2 => 5, 3 => 15, _ => 60 };

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        conn.Execute(
            "UPDATE email_outbox SET status = @status, attempts = @attempts, last_error = @error, next_try_at = @next WHERE id = @Id",
            new { status = final ? "FAILED" : "QUEUED", attempts, error, next = DateTime.UtcNow.AddMinutes(wait).ToString("o"), r.Id }, tx);
        if (final)
            new AuditWriter(conn).Write(_user, "EMAIL_FAILED", $"{EmailKinds.Label(r.Kind)} to {r.ToText}{Dot}{r.Subject}{Dot}{error}", tx);
        tx.Commit();
        return final;
    }

    public void Retry(long id)
    {
        using var conn = _open();
        conn.Execute("UPDATE email_outbox SET status = 'QUEUED', attempts = 0, next_try_at = @now WHERE id = @id AND status = 'FAILED'",
                     new { now = Now(), id });
    }

    // ===== The moments that send an email =====

    // Payment reminders: each payment that still needs a cheque, once it is ReminderDays (default 3) or fewer days away,
    // to every person, each with their own email. Each person gets each reminder once. Returns how many were queued.
    public int QueueDueReminders(IReadOnlyList<CalendarItem> items, IReadOnlyList<EmailPerson> people)
    {
        using var conn = _open();
        var s = LoadSettings(conn, null);
        if (!s.Connected || !s.IsOn(EmailKinds.Reminder)) return 0;

        var due = items.Where(i => i.NeedsAction && i.DaysLeft >= 0 && i.DaysLeft <= s.ReminderDays).ToList();
        var everyone = people.Where(p => EmailRules.IsAddress(p.Address))
                             .GroupBy(p => p.Address.Trim().ToLowerInvariant())
                             .Select(g => g.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Name)) ?? g.First())
                             .ToList();
        if (due.Count == 0 || everyone.Count == 0) return 0;

        var company = Company(conn, null);
        var count = 0;
        foreach (var item in due)
        {
            var itemKey = (item.PlannedId is long plan ? $"plan{plan}" : $"cheque{item.ChequeId}") +
                          ":" + item.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var person in everyone)
            {
                var address = person.Address.Trim().ToLowerInvariant();
                var (subject, html) = EmailTemplates.DueReminder(company, item, person.Name);
                if (Queue(conn, null, EmailKinds.Reminder, new[] { address }, subject, html, $"due:{itemKey}:{address}")) count++;
            }
        }
        return count;
    }

    // Once a day, at the chosen time
    public bool QueueDailySummary(DailyReport d, IReadOnlyList<CalendarItem> dueNext, byte[]? pdf, string? logSeal = null)
    {
        using var conn = _open();
        var s = LoadSettings(conn, null);
        if (!s.Connected || !s.IsOn(EmailKinds.DailySummary)) return false;
        var (subject, html) = EmailTemplates.DailySummary(Company(conn, null), d, dueNext, logSeal);
        return Queue(conn, null, EmailKinds.DailySummary, OfficeRecipients(conn, null, s), subject, html, SummaryKey(d.Date),
                     pdf == null ? null : $"Daily report {d.Date:yyyy-MM-dd}.pdf", pdf);
    }

    public static string SummaryKey(DateTime day) => "summary:" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // key: once per day for "no recent backup"; null for a failed automatic backup (each one is sent)
    public bool QueueBackupWarning(string problem, string? key)
    {
        using var conn = _open();
        var s = LoadSettings(conn, null);
        if (!s.Connected || !s.IsOn(EmailKinds.Backup)) return false;
        var (subject, html) = EmailTemplates.Backup(Company(conn, null), problem);
        return Queue(conn, null, EmailKinds.Backup, OfficeRecipients(conn, null, s), subject, html, key);
    }

    // When a cheque is printed (called inside the same transaction): advice to the payee, if they have an email address
    internal static void OnPrinted(IDbConnection conn, IDbTransaction tx, ChequeRow c)
    {
        if (c.PayeeId == null) return;
        var s = LoadSettings(conn, tx);
        if (!s.Connected || !s.IsOn(EmailKinds.PaymentAdvice)) return;
        var email = conn.ExecuteScalar<string?>("SELECT email FROM payee WHERE id = @id", new { id = c.PayeeId }, tx);
        if (!EmailRules.IsAddress(email)) return;

        var (subject, html) = EmailTemplates.PaymentAdvice(Company(conn, tx), c.PayeeName ?? "", c.NumberText,
                                                           c.AmountCents ?? 0, c.ChequeDate, c.BankName);
        Queue(conn, tx, EmailKinds.PaymentAdvice, new[] { email! }, subject, html, "advice:" + c.Id);
    }

    // Actions that send a security alert to the office
    private static readonly HashSet<string> AlertActions = new()
    {
        "LOGIN_FAILED", "CHEQUE_VOIDED", "CHEQUE_REPRINTED", "CHEQUE_BOOK_DELETED", "BACKUP_RESTORED", "CHEQUE_RETURNED",
        "PASSWORD_RESET", "PASSWORD_RESET_WITH_RECOVERY_KEY", "RECOVERY_USED",
        "USER_ADDED", "USER_REMOVED", "USER_PASSWORD_RESET", "BANK_ACCOUNT_NUMBER_CHANGED",
        "EMAIL_SETTINGS_CHANGED", "EMAIL_ACCOUNT_CONNECTED", "EMAIL_ACCOUNT_DISCONNECTED"
    };

    // Called by AuditWriter for every entry, inside the same transaction
    internal static void OnAudit(IDbConnection conn, IDbTransaction tx, string user, string action, string? details)
    {
        var afterHours = action == "LOGIN" && OutsideWorkingHours(conn, tx, DateTime.Now);
        if (!AlertActions.Contains(action) && !afterHours) return;

        var s = LoadSettings(conn, tx);
        if (!s.Connected || !s.IsOn(EmailKinds.Alert)) return;
        var office = OfficeRecipients(conn, tx, s);
        if (office.Count == 0) return;

        var (text, _) = ActivityLogService.Describe(action, details);
        if (afterHours) text = "Signed in outside working hours";

        // Wrong passwords: at most one alert per person per hour
        var key = action == "LOGIN_FAILED" ? $"alert:{action}:{user}:{DateTime.UtcNow:yyyyMMddHH}" : null;
        var (subject, html) = EmailTemplates.Alert(Company(conn, tx), text, user, Environment.MachineName, DateTime.Now);
        Queue(conn, tx, EmailKinds.Alert, office, subject, html, key);
    }

    private static bool OutsideWorkingHours(IDbConnection conn, IDbTransaction tx, DateTime now)
    {
        var d = conn.Query<(string Key, string Value)>(
            "SELECT setting_key, setting_value FROM app_setting WHERE setting_key IN ('work_start','work_end','work_days')",
            transaction: tx).ToDictionary(x => x.Key, x => x.Value);
        var o = new FlagOptions();
        if (d.TryGetValue("work_start", out var a) && TimeSpan.TryParseExact(a, @"hh\:mm", null, out var start)) o.WorkStart = start;
        if (d.TryGetValue("work_end", out var b) && TimeSpan.TryParseExact(b, @"hh\:mm", null, out var end)) o.WorkEnd = end;
        if (d.TryGetValue("work_days", out var days) && !string.IsNullOrWhiteSpace(days))
            o.WorkDays = days.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => (DayOfWeek)int.Parse(x)).ToHashSet();
        return !o.WorkDays.Contains(now.DayOfWeek) || now.TimeOfDay < o.WorkStart || now.TimeOfDay > o.WorkEnd;
    }

    // Who gets security alerts, the daily summary and backup warnings:
    // the office addresses in Settings → Email, and the Admin's own profile email
    public List<string> OfficeRecipients()
    {
        using var conn = _open();
        return OfficeRecipients(conn, null, LoadSettings(conn, null));
    }

    internal static List<string> OfficeRecipients(IDbConnection conn, IDbTransaction? tx, EmailSettings s)
    {
        var list = s.Recipients.Select(a => a.ToLowerInvariant()).ToList();
        if (AdminEmail(conn, tx) is string admin && !list.Contains(admin)) list.Add(admin);
        return list;
    }

    private static string? AdminEmail(IDbConnection conn, IDbTransaction? tx)
    {
        try
        {
            var email = conn.ExecuteScalar<string?>("SELECT email FROM user_profile WHERE user_name = 'admin'", transaction: tx);
            return EmailRules.IsAddress(email) ? email!.Trim().ToLowerInvariant() : null;
        }
        catch { return null; }      // an older database without profiles
    }

    // ===== Helpers =====

    private const string Select =
        @"SELECT id AS Id, kind AS Kind, to_list AS ToList, subject AS Subject, body_html AS BodyHtml,
                 attachment_name AS AttachmentName, attachment AS Attachment, status AS Status, attempts AS Attempts,
                 last_error AS LastError, created_at AS CreatedAt, sent_at AS SentAt
          FROM email_outbox";

    private static string Company(IDbConnection conn, IDbTransaction? tx)
        => conn.ExecuteScalar<string?>("SELECT name FROM company ORDER BY id LIMIT 1", transaction: tx) is { Length: > 0 } name
            ? name : "Cheque System";

    private static string? Get(IDbConnection conn, string key)
        => conn.ExecuteScalar<string?>("SELECT setting_value FROM app_setting WHERE setting_key = @key", new { key });

    private static void Put(IDbConnection conn, IDbTransaction? tx, string key, string? value)
    {
        if (string.IsNullOrEmpty(value))
            conn.Execute("DELETE FROM app_setting WHERE setting_key = @key", new { key }, tx);
        else
            conn.Execute(
                @"INSERT INTO app_setting (setting_key, setting_value) VALUES (@key, @value)
                  ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value",
                new { key, value }, tx);
    }

    private static string Now() => DateTime.UtcNow.ToString("o");
}
