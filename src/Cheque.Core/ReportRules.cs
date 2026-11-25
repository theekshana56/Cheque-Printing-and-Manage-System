namespace Cheque.Core;

/// <summary>One cheque, with the times already converted to local time.</summary>
public class ChequeFact
{
    public long Id { get; set; }
    public long BookId { get; set; }
    public long Number { get; set; }
    public long? PayeeId { get; set; }
    public string? PayeeName { get; set; }
    public long AmountCents { get; set; }
    public string? ChequeDate { get; set; }
    public string Status { get; set; } = "DRAFT";
    public string? VoidReason { get; set; }
    public DateTime? VoidedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? PrintedAt { get; set; }      // last REAL print

    public string NumberText => Number.ToString("D6");
    public string PayeeText => string.IsNullOrWhiteSpace(PayeeName) ? "(no payee yet)" : PayeeName!;
    public string AmountText => AmountCents > 0 ? $"{Money.Currency} {Money.Format(AmountCents)}" : "";

    public string StatusText => Status switch { "PRINTED" => "Printed", "VOID" => "Void", _ => "Draft" };
    public string PrintedText => PrintedAt?.ToString("dd MMM yyyy HH:mm") ?? "";
    public string VoidedText => VoidedAt?.ToString("dd MMM yyyy HH:mm") ?? "";
    public string TimePrinted => PrintedAt?.ToString("HH:mm") ?? "";
    public string TimeVoided => VoidedAt?.ToString("HH:mm") ?? "";
}

public class Flag
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public long? ChequeId { get; set; }
}

public class FlagOptions
{
    public long LargeAmountCents { get; set; } = 100_000_000;   // LKR 1,000,000.00
    public int VoidsPerDay { get; set; } = 3;
    public TimeSpan WorkStart { get; set; } = new(7, 0, 0);
    public TimeSpan WorkEnd { get; set; } = new(19, 0, 0);
    public HashSet<DayOfWeek> WorkDays { get; set; } = new()
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday
    };
}

public static class ReportRules
{
    public const string VoidAfterPrint = "VOID_AFTER_PRINT";
    public const string Duplicate = "DUPLICATE";
    public const string Large = "LARGE_AMOUNT";
    public const string ManyVoids = "MANY_VOIDS";
    public const string Gap = "NUMBER_GAP";
    public const string AfterHours = "AFTER_HOURS";

    public static List<Flag> Find(IReadOnlyList<ChequeFact> facts, FlagOptions? options = null)
    {
        options ??= new FlagOptions();
        var flags = new List<Flag>();

        // 1. Voided after it was printed
        foreach (var c in facts.Where(c => c.Status == "VOID" && c.PrintedAt != null))
            flags.Add(new Flag
            {
                Code = VoidAfterPrint,
                Title = "Voided after printing",
                ChequeId = c.Id,
                Detail = $"Cheque {c.NumberText} to {c.PayeeText} ({c.AmountText}) was printed, then voided. " +
                         $"Reason: {c.VoidReason}."
            });

        // 2. Same payee and amount more than once (voided cheques ignored)
        var duplicates = facts
            .Where(c => c.Status != "VOID" && c.PayeeId != null && c.AmountCents > 0)
            .GroupBy(c => (c.PayeeId, c.AmountCents))
            .Where(g => g.Count() > 1);
        foreach (var g in duplicates)
        {
            var first = g.First();
            flags.Add(new Flag
            {
                Code = Duplicate,
                Title = "Same payee and amount",
                ChequeId = first.Id,
                Detail = $"{g.Count()} cheques to {first.PayeeText} for {first.AmountText}: " +
                         string.Join(", ", g.Select(c => c.NumberText)) + "."
            });
        }

        // 3. Large amounts
        foreach (var c in facts.Where(c => c.Status != "VOID" && c.AmountCents >= options.LargeAmountCents))
            flags.Add(new Flag
            {
                Code = Large,
                Title = "Large amount",
                ChequeId = c.Id,
                Detail = $"Cheque {c.NumberText} to {c.PayeeText} is for {c.AmountText}."
            });

        // 4. Many voids on one day
        var voidDays = facts
            .Where(c => c.Status == "VOID" && c.VoidedAt != null)
            .GroupBy(c => c.VoidedAt!.Value.Date)
            .Where(g => g.Count() >= options.VoidsPerDay);
        foreach (var g in voidDays)
            flags.Add(new Flag
            {
                Code = ManyVoids,
                Title = "Many voids in one day",
                ChequeId = g.First().Id,
                Detail = $"{g.Count()} cheques were voided on {g.Key:dd MMM yyyy}: " +
                         string.Join(", ", g.Select(c => c.NumberText)) + "."
            });

        // 5. Gaps in cheque numbers, per book
        foreach (var book in facts.GroupBy(c => c.BookId))
        {
            var numbers = book.Select(c => c.Number).ToHashSet();
            var low = numbers.Min();
            var high = numbers.Max();
            long? start = null;
            for (var n = low; n <= high + 1; n++)
            {
                var missing = n <= high && !numbers.Contains(n);
                if (missing && start == null) start = n;
                if (!missing && start != null)
                {
                    var end = n - 1;
                    flags.Add(new Flag
                    {
                        Code = Gap,
                        Title = "Gap in cheque numbers",
                        Detail = start == end
                            ? $"Cheque {start:D6} has no record."
                            : $"Cheques {start:D6} to {end:D6} have no record."
                    });
                    start = null;
                }
            }
        }

        // 6. Printed outside working hours
        // 6. Printed outside working time (hours and days come from the company's settings)
        foreach (var c in facts.Where(c => c.PrintedAt != null))
        {
            var t = c.PrintedAt!.Value;
            var offDay = !options.WorkDays.Contains(t.DayOfWeek);
            if (offDay || t.TimeOfDay < options.WorkStart || t.TimeOfDay >= options.WorkEnd)
                flags.Add(new Flag
                {
                    Code = AfterHours,
                    Title = "Printed after hours",
                    ChequeId = c.Id,
                    Detail = $"Cheque {c.NumberText} to {c.PayeeText} was printed on {t:ddd dd MMM yyyy} at {t:HH:mm}."
                });
        }

        return flags;
    }
}

public class DailyReport
{
    public DateTime Date { get; set; }
    public List<ChequeFact> Printed { get; set; } = new();
    public long PrintedCents { get; set; }
    public List<ChequeFact> Voided { get; set; } = new();
    public int DraftsCreated { get; set; }
    public List<Flag> Flags { get; set; } = new();

    public static DailyReport Build(IReadOnlyList<ChequeFact> facts, DateTime day, IReadOnlyList<Flag> allFlags)
    {
        var date = day.Date;
        var report = new DailyReport { Date = date };

        report.Printed = facts.Where(c => c.PrintedAt?.Date == date).OrderBy(c => c.PrintedAt).ToList();
        report.PrintedCents = report.Printed.Sum(c => c.AmountCents);
        report.Voided = facts.Where(c => c.VoidedAt?.Date == date).OrderBy(c => c.VoidedAt).ToList();
        report.DraftsCreated = facts.Count(c => c.CreatedAt?.Date == date);

        var todays = report.Printed.Concat(report.Voided).Select(c => c.Id).ToHashSet();
        report.Flags = allFlags.Where(f => f.ChequeId != null && todays.Contains(f.ChequeId.Value)).ToList();
        return report;
    }
}