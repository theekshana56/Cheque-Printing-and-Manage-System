using System.Data;
using Cheque.Core;
using Dapper;

namespace Cheque.Data;

public class SettingsService
{
    private readonly Func<IDbConnection> _open;
    private readonly string _user;

    public SettingsService(Func<IDbConnection> open, string user)
    {
        _open = open;
        _user = user;
    }

    private class Pair
    {
        public string Name { get; set; } = "";
        public string Value { get; set; } = "";
    }

    /// <summary>The company's limits. Anything not saved yet uses the defaults.</summary>
    public FlagOptions LoadFlagOptions()
    {
        Dictionary<string, string> saved;
        using (var conn = _open())
        {
            saved = conn.Query<Pair>("SELECT setting_key AS Name, setting_value AS Value FROM app_setting")
                        .ToDictionary(p => p.Name, p => p.Value);
        }

        var o = new FlagOptions();

        if (saved.TryGetValue("work_start", out var s) && TimeSpan.TryParseExact(s, @"hh\:mm", null, out var start))
            o.WorkStart = start;
        if (saved.TryGetValue("work_end", out var e) && TimeSpan.TryParseExact(e, @"hh\:mm", null, out var end))
            o.WorkEnd = end;
        if (saved.TryGetValue("work_days", out var d) && !string.IsNullOrWhiteSpace(d))
            o.WorkDays = d.Split(',', StringSplitOptions.RemoveEmptyEntries)
                          .Select(x => (DayOfWeek)int.Parse(x)).ToHashSet();
        if (saved.TryGetValue("large_amount_cents", out var l) && long.TryParse(l, out var large))
            o.LargeAmountCents = large;
        if (saved.TryGetValue("voids_per_day", out var v) && int.TryParse(v, out var voids))
            o.VoidsPerDay = voids;

        return o;
    }

    public void SaveFlagOptions(FlagOptions o)
    {
        if (o.WorkStart >= o.WorkEnd) throw new ArgumentException("Closing time must be after opening time.");
        if (o.WorkDays.Count == 0) throw new ArgumentException("Choose at least one working day.");
        if (o.VoidsPerDay < 1) throw new ArgumentException("Voids per day must be at least 1.");
        if (o.LargeAmountCents <= 0) throw new ArgumentException("The large-amount limit must be more than zero.");

        var days = string.Join(",", o.WorkDays.OrderBy(x => ((int)x + 6) % 7).Select(x => (int)x));   // Monday first

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        void Put(string key, string value) => conn.Execute(
            @"INSERT INTO app_setting (setting_key, setting_value) VALUES (@key, @value)
              ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value",
            new { key, value }, tx);

        Put("work_start", o.WorkStart.ToString(@"hh\:mm"));
        Put("work_end", o.WorkEnd.ToString(@"hh\:mm"));
        Put("work_days", days);
        Put("large_amount_cents", o.LargeAmountCents.ToString());
        Put("voids_per_day", o.VoidsPerDay.ToString());

        new AuditWriter(conn).Write(_user, "SETTINGS_CHANGED",
            $"Working time {o.WorkStart:hh\\:mm}-{o.WorkEnd:hh\\:mm}; days {string.Join("/", o.WorkDays.OrderBy(x => ((int)x + 6) % 7).Select(x => x.ToString()[..3]))}; " +
            $"large amount {Money.Currency} {Money.Format(o.LargeAmountCents)}; voids per day {o.VoidsPerDay}", tx);

        tx.Commit();
    }


    // Where the program looks for update.json (an https address). Empty until the Admin sets it.
    public string UpdateAddress()
    {
        using var conn = _open();
        return conn.ExecuteScalar<string?>("SELECT setting_value FROM app_setting WHERE setting_key = 'update_address'") ?? "";
    }

    public void SaveUpdateAddress(string address)
    {
        address = (address ?? "").Trim();
        if (address.Length > 300) throw new ArgumentException("The update address is too long.");
        if (address.Length > 0 && !(Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
            throw new ArgumentException("The update address must start with https://");

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        conn.Execute(
            @"INSERT INTO app_setting (setting_key, setting_value) VALUES ('update_address', @address)
              ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value",
            new { address }, tx);
        new AuditWriter(conn).Write(_user, "SETTINGS_CHANGED", $"Update address set to {(address.Length == 0 ? "(none)" : address)}", tx);
        tx.Commit();
    }

    // "Excel-style page setup": print on a page of exactly the cheque's size. Off unless the person turns it on.
    public bool ExcelPageSetup()
    {
        using var conn = _open();
        return conn.ExecuteScalar<string?>("SELECT setting_value FROM app_setting WHERE setting_key = 'excel_page_setup'") == "1";
    }

    public void SaveExcelPageSetup(bool on)
    {
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        conn.Execute(
            @"INSERT INTO app_setting (setting_key, setting_value) VALUES ('excel_page_setup', @value)
              ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value",
            new { value = on ? "1" : "0" }, tx);
        new AuditWriter(conn).Write(_user, "SETTINGS_CHANGED",
            on ? "Excel-style page setup turned on for printing" : "Excel-style page setup turned off for printing", tx);
        tx.Commit();
    }

    // Cheques at or above this amount need the Admin's approval before printing (0 = no approval needed)
    public long ApprovalLimitCents()
    {
        using var conn = _open();
        return ChequeService.ApprovalLimit(conn, null);
    }

    public void SaveApprovalLimit(long cents)
    {
        if (cents < 0) throw new ArgumentException("The approval limit cannot be below zero.");
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        conn.Execute(
            @"INSERT INTO app_setting (setting_key, setting_value) VALUES ('approval_limit_cents', @value)
              ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value",
            new { value = cents.ToString(System.Globalization.CultureInfo.InvariantCulture) }, tx);
        new AuditWriter(conn).Write(_user, "SETTINGS_CHANGED",
            cents == 0 ? "Approval of large cheques turned off"
                       : $"Cheques of {Money.Currency} {Money.Format(cents)} or more need the Admin's approval", tx);
        tx.Commit();
    }

    // A printed cheque is taken as cleared this many working days after its date (0 = off, the default)
    public int AutoClearDays()
    {
        using var conn = _open();
        return ChequeService.AutoClearDays(conn, null);
    }

    public void SaveAutoClearDays(int days)
    {
        if (days < 0 || days > ChequeRules.MaxAutoClearDays)
            throw new ArgumentException($"The working days must be from 1 to {ChequeRules.MaxAutoClearDays} (0 turns it off).");
        using var conn = _open();
        using var tx = conn.BeginTransaction();
        conn.Execute(
            @"INSERT INTO app_setting (setting_key, setting_value) VALUES ('auto_clear_days', @value)
              ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value",
            new { value = days.ToString(System.Globalization.CultureInfo.InvariantCulture) }, tx);
        new AuditWriter(conn).Write(_user, "SETTINGS_CHANGED",
            days == 0 ? "Automatic clearing of printed cheques turned off"
                      : $"Printed cheques are taken as cleared {days} working day{(days == 1 ? "" : "s")} after their date", tx);
        tx.Commit();
    }

    public string CompanyName()
    {
        using var conn = _open();
        return conn.ExecuteScalar<string?>("SELECT name FROM company ORDER BY id LIMIT 1") ?? "";
    }

    public void SaveCompanyName(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length > 80) throw new ArgumentException("The company name is too long (80 letters at most).");

        using var conn = _open();
        using var tx = conn.BeginTransaction();

        var id = conn.ExecuteScalar<long?>("SELECT id FROM company ORDER BY id LIMIT 1", transaction: tx);
        if (id == null) conn.Execute("INSERT INTO company (name) VALUES (@name)", new { name }, tx);
        else conn.Execute("UPDATE company SET name = @name WHERE id = @id", new { name, id }, tx);

        new AuditWriter(conn).Write(_user, "SETTINGS_CHANGED", $"Company name set to \"{name}\"", tx);
        tx.Commit();
    }

    // ===== The company logo, shown at the top of every page (a small PNG, kept with the company's data) =====

    private const string LogoKey = "company_logo";
    public const int MaxLogoBytes = 200 * 1024;

    public byte[]? CompanyLogo()
    {
        using var conn = _open();
        var text = conn.ExecuteScalar<string?>("SELECT setting_value FROM app_setting WHERE setting_key = @key", new { key = LogoKey });
        if (string.IsNullOrEmpty(text)) return null;
        try { return Convert.FromBase64String(text); }
        catch (FormatException) { return null; }
    }

    // null removes the logo
    public void SaveCompanyLogo(byte[]? png)
    {
        if (png != null && png.Length > MaxLogoBytes)
            throw new ArgumentException("That logo is too large. Please choose a smaller picture.");

        using var conn = _open();
        using var tx = conn.BeginTransaction();
        if (png == null)
            conn.Execute("DELETE FROM app_setting WHERE setting_key = @key", new { key = LogoKey }, tx);
        else
            conn.Execute(
                @"INSERT INTO app_setting (setting_key, setting_value) VALUES (@key, @value)
                  ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value",
                new { key = LogoKey, value = Convert.ToBase64String(png) }, tx);
        new AuditWriter(conn).Write(_user, "SETTINGS_CHANGED", png == null ? "Company logo removed" : "Company logo changed", tx);
        tx.Commit();
    }
}
