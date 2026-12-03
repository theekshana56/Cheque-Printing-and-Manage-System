namespace Cheque.Core;

public record VoidReason(string Code, string Text);

public static class ChequeRules
{
    public static readonly IReadOnlyList<VoidReason> VoidReasons = new[]
    {
        new VoidReason("MISPRINT", "Misprint or printer problem"),
        new VoidReason("WRONG_AMOUNT", "Wrong amount"),
        new VoidReason("WRONG_PAYEE", "Wrong payee"),
        new VoidReason("WRONG_DATE", "Wrong date"),
        new VoidReason("LOST", "Cheque lost or damaged"),
        new VoidReason("CANCELLED", "Payment cancelled"),
        new VoidReason("OTHER", "Other (describe in the note)")
    };

    public static VoidReason? FindVoidReason(string? code)
        => VoidReasons.FirstOrDefault(r => r.Code == code);

    // Why the bank sent a cheque back unpaid (the usual reasons on a Sri Lankan cheque return notice)
    public static readonly IReadOnlyList<VoidReason> ReturnReasons = new[]
    {
        new VoidReason("FUNDS", "Insufficient funds"),
        new VoidReason("SIGNATURE", "Signature differs or is missing"),
        new VoidReason("STOPPED", "Payment stopped"),
        new VoidReason("WORDS_FIGURES", "Words and figures differ"),
        new VoidReason("ALTERATION", "Alteration needs full signature"),
        new VoidReason("DATE", "Post-dated or out of date"),
        new VoidReason("ACCOUNT", "Account closed or not in order"),
        new VoidReason("OTHER", "Other (describe in the note)")
    };

    public static VoidReason? FindReturnReason(string? code)
        => ReturnReasons.FirstOrDefault(r => r.Code == code);

    // ===== Cleared automatically =====

    public const int DefaultAutoClearDays = 3;
    public const int MaxAutoClearDays = 30;
    // Only cheques that became due recently are cleared automatically: turning it on does not clear old cheques
    // that may never have been deposited (those stay waiting for the Admin)
    public const int AutoClearLookBackDays = 30;

    // The day a printed cheque is taken as cleared: this many working days (Monday to Friday) after its date
    public static DateTime AutoClearDay(DateTime chequeDate, int workingDays)
    {
        var day = chequeDate.Date;
        var left = workingDays;
        while (left > 0)
        {
            day = day.AddDays(1);
            if (day.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday) left--;
        }
        return day;
    }

    // The words that can be typed in a search box to find cheques by what the bank did
    public static string? BankStatusWord(string word) => word.Trim().ToLowerInvariant() switch
    {
        "waiting" or "uncleared" or "pending" => "WAITING",
        "cleared" or "paid" => "CLEARED",
        "auto" or "autocleared" => "AUTO",
        "returned" or "bounced" or "dishonoured" or "dishonored" => "RETURNED",
        _ => null
    };
}