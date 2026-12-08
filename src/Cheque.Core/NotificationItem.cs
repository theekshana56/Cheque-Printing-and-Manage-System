using System.Globalization;

namespace Cheque.Core;

public static class NotificationKinds
{
    public const string Payment = "PAYMENT";
    public const string Update = "UPDATE";
    public const string System = "SYSTEM";
}

// One line in the notifications list
public class NotificationItem
{
    public long Id { get; set; }
    public string Kind { get; set; } = NotificationKinds.System;
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string CreatedAt { get; set; } = "";     // UTC, ISO 8601
    public string? ResolvedAt { get; set; }
    public bool IsRead { get; set; }

    // Used by the screens only
    public bool IsDone => ResolvedAt != null;

    // Notices about one cheque (returned, stale, waiting for approval): their key ends with the cheque's id
    public long? ChequeId => Key.Split('|') is { Length: 2 } p && (p[0] is "returned" or "stale" or "approve")
                             && long.TryParse(p[1], out var id) ? id : null;
    public bool IsAboutCheque => ChequeId != null;
    public bool IsNew => !IsRead && !IsDone;
    // An overdue payment that is still open (shown with a red "Overdue" label)
    public bool IsOverdue => !IsDone && Kind == NotificationKinds.Payment
                             && Title.StartsWith("Overdue", StringComparison.Ordinal);
    public string Icon => Kind switch
    {
        NotificationKinds.Payment => "",
        NotificationKinds.Update => "",
        _ => ""
    };
    public string KindText => Kind switch
    {
        NotificationKinds.Payment => "Payment",
        NotificationKinds.Update => "Program update",
        _ => "System"
    };
    public string StateText => IsDone ? (Kind == NotificationKinds.Update ? "Installed" : "Done") : "";
    public string TimeText => When(CreatedAt, DateTime.Now);

    // "Just now", "25 min ago", "Today 14:05", "Yesterday 09:10", "3 Dec 2026"
    public static string When(string isoUtc, DateTime now)
    {
        if (!DateTime.TryParse(isoUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)) return "";
        var local = t.Kind == DateTimeKind.Utc ? t.ToLocalTime() : t;
        var ago = now - local;
        if (ago.TotalMinutes < 1) return "Just now";
        if (ago.TotalMinutes < 60) return $"{(int)ago.TotalMinutes} min ago";
        if (local.Date == now.Date) return "Today " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (local.Date == now.Date.AddDays(-1)) return "Yesterday " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return local.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    }

    // The words of a payment reminder, from a calendar item
    public static (string Key, string Title, string Body) ForPayment(CalendarItem i)
    {
        var day = CalendarRules.Day(i.Date);
        var key = $"pay|{i.Kind}|{i.PlannedId}|{i.ChequeId}|{day}";
        var title = i.Kind switch
        {
            CalendarItem.Overdue => $"Overdue: {i.PayeeName}",
            CalendarItem.Printed => $"Cheque {i.ChequeNumber} to {i.PayeeName} is dated {i.Date:d MMM}",
            CalendarItem.Draft => $"Cheque {i.ChequeNumber} to {i.PayeeName} is not printed yet",
            _ => $"Payment due {i.Date:d MMM}: {i.PayeeName}"
        };
        var parts = new List<string> { i.AmountText, i.DateText };
        if (!string.IsNullOrWhiteSpace(i.BankText)) parts.Add(i.BankText!);
        if (!string.IsNullOrWhiteSpace(i.Note)) parts.Add(i.Note!);
        if (i.Kind == CalendarItem.Printed) parts.Add("keep the money in the account");
        if (i.Kind is CalendarItem.Planned or CalendarItem.Overdue) parts.Add("no cheque written yet");
        return (key, title, string.Join("  ·  ", parts));
    }
}
