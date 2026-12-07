using System.Globalization;

namespace Cheque.Core;

// How often a planned payment comes round
public static class Repeats
{
    public const string Once = "ONCE";
    public const string Weekly = "WEEKLY";
    public const string Monthly = "MONTHLY";
    public const string Yearly = "YEARLY";

    public static readonly string[] All = { Once, Weekly, Monthly, Yearly };

    public static string Label(string? repeat) => repeat switch
    {
        Once => "Once",
        Weekly => "Every week",
        Monthly => "Every month",
        Yearly => "Every year",
        _ => repeat ?? ""
    };

    public static bool IsValid(string? repeat) => repeat != null && All.Contains(repeat);
}

// A payment the company knows is coming: rent, a supplier on credit terms, a loan instalment
public class PlannedPayment
{
    public long Id { get; set; }
    public long PayeeId { get; set; }
    public string PayeeName { get; set; } = "";
    public long? BankAccountId { get; set; }
    public string? BankName { get; set; }
    public string? Last4 { get; set; }
    public long AmountCents { get; set; }
    public string FirstDate { get; set; } = "";      // yyyy-MM-dd
    public string Repeat { get; set; } = Repeats.Monthly;
    public string? EndDate { get; set; }             // yyyy-MM-dd, or null for no end
    public int RemindDays { get; set; } = 3;         // how many days before the due date to remind
    public string? Note { get; set; }
    public bool IsActive { get; set; } = true;

    // Used by the screens only
    public string AmountText => Money.Format(AmountCents);
    public string RepeatText => Repeats.Label(Repeat) + (EndDate == null || Repeat == Repeats.Once ? "" : $" until {EndDate}");
    public string BankText => BankName == null ? "Any account" : $"{BankName} •••• {Last4}";
    public string RemindText => RemindDays == 0 ? "On the day" : RemindDays == 1 ? "1 day before" : $"{RemindDays} days before";
    public string Status => IsActive ? "Active" : "Stopped";
    public string ToggleText => IsActive ? "Stop" : "Resume";
    public string NextText { get; set; } = "";       // filled in by the service: the next date still to pay
}

// One line in the calendar
public class CalendarItem
{
    public const string Printed = "PRINTED";     // a printed cheque dated this day: the money can leave the bank
    public const string Draft = "DRAFT";         // a cheque written but not printed yet
    public const string Planned = "PLANNED";     // a planned payment with no cheque written yet
    public const string Overdue = "OVERDUE";     // a planned payment whose day has passed with no cheque
    public const string Void = "VOID";           // a cancelled cheque or spoiled leaf (on its cheque date, or the day it was voided)

    public DateTime Date { get; set; }
    public string Kind { get; set; } = Planned;
    public string PayeeName { get; set; } = "";
    public long AmountCents { get; set; }
    public string? BankText { get; set; }
    public long? BankAccountId { get; set; }
    public long? ChequeId { get; set; }
    public string? ChequeNumber { get; set; }
    public long? PlannedId { get; set; }
    public long? PayeeId { get; set; }
    public string? Note { get; set; }
    public int RemindDays { get; set; }

    // A printed cheque at the bank: null while waiting, CLEARED (paid) or RETURNED
    public string? ClearStatus { get; set; }
    public bool ClearAuto { get; set; }
    public bool IsCleared => Kind == Printed && ClearStatus == "CLEARED";
    public bool IsReturned => Kind == Printed && ClearStatus == "RETURNED";
    public bool IsAutoCleared => IsCleared && ClearAuto;
    // ✓ only when the money has left the account; ✕ when it came back or is void; nothing while it waits at the bank
    public string TickText => IsCleared ? "\u2713 " : IsReturned || Kind == Void ? "\u2715 " : "";
    public string BadgeText => TickText + DaysText;

    // Used by the screens only
    public string AmountText => Kind == Void && AmountCents == 0 ? "—" : $"{Money.Currency} {Money.Format(AmountCents)}";
    public string DateText => Date.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture);
    public bool IsPlanned => PlannedId != null;

    // How long is left: the calendar colours each payment by this (green far away, red close, dark red overdue)
    public int DaysLeft => (Date.Date - DateTime.Today).Days;
    public bool NeedsAction => Kind != Printed && Kind != Void;   // printed or void: nothing left to do
    public bool IsVoid => Kind == Void;
    public string DaysText => Kind == Void ? "Void"
        : Kind == Printed ? (IsReturned ? "Returned" : IsAutoCleared ? "Cleared (auto)" : IsCleared ? "Cleared" : "Printed")
        : DaysLeft < 0 ? $"{-DaysLeft} {(DaysLeft == -1 ? "day" : "days")} overdue"
        : DaysLeft == 0 ? "Due today"
        : $"{DaysLeft} {(DaysLeft == 1 ? "day" : "days")} left";
    public bool IsLate => NeedsAction && DaysLeft < 0;
    public string KindText => Kind switch
    {
        Printed => IsReturned ? $"Cheque {ChequeNumber} returned by the bank"
                 : IsAutoCleared ? $"Cheque {ChequeNumber} taken as cleared (not confirmed yet)"
                 : IsCleared ? $"Cheque {ChequeNumber} cleared"
                 : $"Cheque {ChequeNumber} printed, waiting at the bank",
        Draft => $"Cheque {ChequeNumber} not printed yet",
        Void => $"Cheque {ChequeNumber} void",
        Overdue => "Overdue: no cheque written",
        _ => "Planned: no cheque written yet"
    };
    public string Detail => string.Join("  ·  ", new[] { KindText, BankText, Note }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

public static class CalendarRules
{
    public const int MaxRemindDays = 30;
    public const int OverdueLookBackDays = 90;      // overdue items older than this are not shown any more

    public static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateTime? ParseDay(string? text)
        => DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.Date
            : null;

    // Every due date of the plan between from and to (both included).
    // A monthly plan on the 31st falls on the last day of shorter months.
    public static IEnumerable<DateTime> Occurrences(PlannedPayment p, DateTime from, DateTime to)
    {
        var first = ParseDay(p.FirstDate);
        if (first == null || to < from) yield break;
        var end = ParseDay(p.EndDate);
        var last = end != null && end < to.Date ? end.Value : to.Date;

        if (p.Repeat == Repeats.Once)
        {
            if (first >= from.Date && first <= last) yield return first.Value;
            yield break;
        }

        // Jump close to 'from' first, so a plan started years ago does not walk through every date
        var n = 0;
        if (from.Date > first)
        {
            n = p.Repeat switch
            {
                Repeats.Weekly => (int)((from.Date - first.Value).TotalDays / 7),
                Repeats.Monthly => (from.Year - first.Value.Year) * 12 + from.Month - first.Value.Month - 1,
                Repeats.Yearly => from.Year - first.Value.Year - 1,
                _ => 0
            };
            n = Math.Max(0, n);
        }

        for (var guard = 0; guard < 2000; guard++, n++)
        {
            var d = p.Repeat switch
            {
                Repeats.Weekly => first.Value.AddDays(7 * n),
                Repeats.Monthly => first.Value.AddMonths(n),
                Repeats.Yearly => first.Value.AddYears(n),
                _ => first.Value
            };
            if (d > last) yield break;
            if (d >= from.Date) yield return d;
        }
    }

    // Problems with a plan before it is saved, or null when it is fine
    public static string? Problem(PlannedPayment p)
    {
        if (p.PayeeId <= 0) return "Choose the payee.";
        if (p.AmountCents <= 0) return "Enter an amount greater than zero.";
        if (p.AmountCents > 100_000_000_000L) return "The amount is too large.";
        if (!Repeats.IsValid(p.Repeat)) return "Choose how often it repeats.";
        var first = ParseDay(p.FirstDate);
        if (first == null) return "Choose the due date.";
        if (p.EndDate != null)
        {
            var end = ParseDay(p.EndDate);
            if (end == null) return "The end date is not a valid date.";
            if (end < first) return "The end date is before the first due date.";
        }
        if (p.RemindDays < 0 || p.RemindDays > MaxRemindDays) return $"Remind between 0 and {MaxRemindDays} days before.";
        if (p.Note != null && p.Note.Length > 200) return "The note is too long (200 characters at most).";
        return null;
    }

    // The short text for a reminder: "2 payments are due in the next 3 days (LKR 45,000.00) · 1 is overdue"
    public static string? ReminderText(IReadOnlyCollection<CalendarItem> due)
    {
        if (due.Count == 0) return null;
        var overdue = due.Count(i => i.Kind == CalendarItem.Overdue);
        var today = due.Count(i => i.Kind != CalendarItem.Overdue && i.Date == DateTime.Today);
        var soon = due.Count - overdue - today;
        var total = due.Sum(i => i.AmountCents);

        var parts = new List<string>();
        if (overdue > 0) parts.Add($"{overdue} overdue");
        if (today > 0) parts.Add($"{today} due today");
        if (soon > 0) parts.Add($"{soon} due soon");
        return $"{string.Join(", ", parts)}. Total {Money.Currency} {Money.Format(total)}.";
    }
}

// What a new cheque starts with when it is written from a planned payment
public class ChequePrefill
{
    public long PayeeId { get; set; }
    public long AmountCents { get; set; }
    public DateTime Date { get; set; }
    public long? BankAccountId { get; set; }
    public string? InvoiceRef { get; set; }
    public string? PoNumber { get; set; }
    public string? Memo { get; set; }
}
