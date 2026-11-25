namespace Cheque.Core;

public static class AmountInWords
{
    private static readonly string[] Ones =
    {
        "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten",
        "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"
    };

    private static readonly string[] Tens =
    {
        "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"
    };

    // 125050 -> "One Thousand Two Hundred and Fifty Rupees and Fifty Cents Only"
    public static string English(long cents)
    {
        if (cents < 0) throw new ArgumentOutOfRangeException(nameof(cents));

        var whole = cents / 100;
        var rest = (int)(cents % 100);
        if (whole == 0 && rest == 0) return "Zero Rupees Only";

        var parts = new List<string>();
        if (whole > 0) parts.Add(Number(whole) + (whole == 1 ? " Rupee" : " Rupees"));
        if (rest > 0) parts.Add(Number(rest) + (rest == 1 ? " Cent" : " Cents"));
        return string.Join(" and ", parts) + " Only";
    }

    private static string Number(long n)
    {
        var groups = new (long Size, string Name)[]
        {
            (1_000_000_000, "Billion"), (1_000_000, "Million"), (1_000, "Thousand")
        };

        var parts = new List<string>();
        foreach (var (size, name) in groups)
        {
            var count = n / size;
            if (count > 0)
            {
                parts.Add(Below1000((int)count) + " " + name);
                n %= size;
            }
        }

        if (n > 0)
        {
            if (parts.Count > 0 && n < 100) parts.Add("and");   // "One Thousand and Five"
            parts.Add(Below1000((int)n));
        }
        return string.Join(" ", parts);
    }

    private static string Below1000(int n)
    {
        var parts = new List<string>();
        if (n >= 100)
        {
            parts.Add(Ones[n / 100] + " Hundred");
            n %= 100;
            if (n > 0) parts.Add("and");
        }
        if (n >= 20)
        {
            var tens = Tens[n / 10];
            n %= 10;
            parts.Add(n > 0 ? tens + "-" + Ones[n] : tens);
        }
        else if (n > 0)
        {
            parts.Add(Ones[n]);
        }
        return string.Join(" ", parts);
    }
}