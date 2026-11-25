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
}