using System.Globalization;

namespace Cheque.Core;

public static class Money
{
    public const string Currency = "LKR";      // becomes a company setting later

    // 125050 -> "1,250.50"
    public static string Format(long cents)
        => (cents / 100m).ToString("N2", CultureInfo.InvariantCulture);

    // "1,250.50" -> 125050. Rejects zero, negatives, more than 2 decimals and silly sizes.
    public static bool TryParseCents(string? text, out long cents)
    {
        cents = 0;
        var s = (text ?? "").Trim().Replace(",", "");
        if (!decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d))
            return false;
        if (d <= 0 || d != Math.Round(d, 2) || d > 1_000_000_000m)
            return false;

        cents = (long)(d * 100m);
        return true;
    }
}