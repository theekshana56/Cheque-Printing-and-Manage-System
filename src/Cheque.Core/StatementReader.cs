using System.Globalization;
using System.Text.RegularExpressions;

namespace Cheque.Core;

// Reading a bank statement downloaded from online banking (CSV or Excel): which column is which, and each line's
// date, cheque number, amount and description. Banks lay their files out differently, so the columns are guessed
// from the headings and the person can change the guess.
public class StatementMapping
{
    public int HeaderRow { get; set; } = -1;     // -1: no heading row
    public int DateCol { get; set; } = -1;
    public int ChequeCol { get; set; } = -1;     // -1: the cheque number is read from the description
    public int DescCol { get; set; } = -1;
    public int DebitCol { get; set; } = -1;      // money out (withdrawals), or one signed amount column
    public int CreditCol { get; set; } = -1;     // money in (deposits, reversals)
}

public class StatementLine
{
    public int RowNumber { get; set; }           // in the file, from 1
    public DateTime? Date { get; set; }
    public int? ChequeNumber { get; set; }
    public long? DebitCents { get; set; }
    public long? CreditCents { get; set; }
    public string Description { get; set; } = "";
    public bool LooksReturned { get; set; }      // "cheque returned", "unpaid", "dishonoured" ...

    public long? AmountCents => DebitCents ?? CreditCents;
}

public static class StatementReader
{
    private static readonly string[] DateWords = { "value date", "txn date", "transaction date", "posting date", "date" };
    private static readonly string[] ChequeWords = { "cheque no", "cheque number", "chq no", "chq. no", "cheque", "chq", "instrument", "ref" };
    private static readonly string[] DescWords = { "description", "narration", "particulars", "details", "remarks", "transaction" };
    private static readonly string[] DebitWords = { "debit", "withdrawal", "withdrawals", "dr", "paid out", "amount" };
    private static readonly string[] CreditWords = { "credit", "deposit", "deposits", "cr", "paid in" };

    private static readonly Regex ReturnedWords = new(
        @"\b(RETURN|RETURNED|RTN|RTD|UNPAID|DISHONOU?RED|REFER\s+TO\s+DRAWER|R/D|INSUFF|INSUFFICIENT|STOPPED|STOP\s+PAY)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ChequeInText = new(
        @"(?:CHQ|CHEQUE|CHK|CHEQ|INWARD|CLG)\D{0,30}?(\d{4,9})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Finds the heading row (in the first 30 rows) and the column of each kind
    public static StatementMapping Guess(IReadOnlyList<string[]> rows)
    {
        var best = new StatementMapping();
        var bestScore = 0;
        for (var r = 0; r < Math.Min(rows.Count, 30); r++)
        {
            var heads = rows[r].Select(h => (h ?? "").Trim().ToLowerInvariant()).ToArray();
            var m = new StatementMapping { HeaderRow = r };
            var used = new HashSet<int>();
            m.DateCol = Find(heads, DateWords, used);
            m.ChequeCol = Find(heads, ChequeWords, used);
            m.DescCol = Find(heads, DescWords, used);
            m.DebitCol = Find(heads, DebitWords, used);
            m.CreditCol = Find(heads, CreditWords, used);
            var score = new[] { m.DateCol, m.ChequeCol, m.DescCol, m.DebitCol, m.CreditCol }.Count(c => c >= 0);
            if (score > bestScore && m.DateCol >= 0) { best = m; bestScore = score; }
        }
        return best;
    }

    private static int Find(string[] heads, string[] words, HashSet<int> used)
    {
        foreach (var w in words)
            for (var i = 0; i < heads.Length; i++)
                if (!used.Contains(i) && (heads[i] == w || heads[i].StartsWith(w + " ") || heads[i].StartsWith(w + ".")
                                          || heads[i].Contains(w) && w.Length > 3))
                {
                    used.Add(i);
                    return i;
                }
        return -1;
    }

    // The lines with a date and an amount (opening balance lines and empty rows are left out)
    public static List<StatementLine> Lines(IReadOnlyList<string[]> rows, StatementMapping m)
    {
        var list = new List<StatementLine>();
        for (var r = m.HeaderRow + 1; r < rows.Count; r++)
        {
            var row = rows[r];
            string Cell(int c) => c >= 0 && c < row.Length ? (row[c] ?? "").Trim() : "";

            if (!TryDate(Cell(m.DateCol), out var date)) continue;
            var desc = Cell(m.DescCol);
            long? debit = null, credit = null;
            if (TryAmount(Cell(m.DebitCol), out var d, out var negative))
            {
                // One signed column: minus is money out
                if (m.CreditCol < 0 && negative) debit = d;
                else if (m.CreditCol < 0 && !negative && d > 0) credit = d;
                else if (d > 0) debit = d;
            }
            if (TryAmount(Cell(m.CreditCol), out var c2, out _) && c2 > 0) credit = c2;
            if (debit == null && credit == null) continue;

            list.Add(new StatementLine
            {
                RowNumber = r + 1,
                Date = date,
                ChequeNumber = ChequeNumberOf(Cell(m.ChequeCol), desc),
                DebitCents = debit,
                CreditCents = credit,
                Description = desc,
                LooksReturned = ReturnedWords.IsMatch(desc)
            });
        }
        return list;
    }

    public static int? ChequeNumberOf(string cell, string description)
    {
        var digits = new string((cell ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length is >= 1 and <= 9 && int.TryParse(digits, out var n) && n > 0) return n;
        var m = ChequeInText.Match(description ?? "");
        return m.Success && int.TryParse(m.Groups[1].Value, out var t) ? t : null;
    }

    private static readonly string[] DateFormats =
    {
        "yyyy-MM-dd", "yyyy/MM/dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy",
        "dd-MMM-yyyy", "d-MMM-yyyy", "dd MMM yyyy", "d MMM yyyy", "dd-MMM-yy", "dd/MM/yy", "yyyyMMdd",
        "yyyy-MM-dd HH:mm:ss", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "M/d/yyyy h:mm:ss tt"
    };

    // Sri Lankan statements write the day first (31/12/2026). Excel files may hold a day number instead.
    public static bool TryDate(string s, out DateTime date)
    {
        date = default;
        s = (s ?? "").Trim();
        if (s.Length == 0) return false;
        if (DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date))
        {
            date = date.Date;
            return date.Year is > 2000 and < 2100;
        }
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 36526 and < 73051)
        {
            date = DateTime.FromOADate(serial).Date;     // an Excel date
            return true;
        }
        return false;
    }

    // "12,567.00", "LKR 1,234.50", "(500.00)", "-500.00", "1,234.00 DR"
    public static bool TryAmount(string s, out long cents, out bool negative)
    {
        cents = 0;
        negative = false;
        s = (s ?? "").Trim().ToUpperInvariant();
        if (s.Length == 0 || s == "-") return false;
        if (s.EndsWith("DR")) { negative = true; s = s[..^2]; }
        else if (s.EndsWith("CR")) s = s[..^2];
        if (s.StartsWith("(") && s.EndsWith(")")) { negative = true; s = s[1..^1]; }
        s = s.Replace("LKR", "").Replace("RS.", "").Replace("RS", "").Replace(",", "").Replace(" ", "");
        if (s.StartsWith("-")) { negative = true; s = s[1..]; }
        if (!decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d)) return false;
        cents = (long)Math.Round(d * 100m);
        return true;
    }
}

// One statement line and what will happen to it
public class StatementMatch
{
    public StatementLine Line { get; set; } = new();
    public ChequeRow? Cheque { get; set; }
    public string Action { get; set; } = "";       // "CLEAR", "RETURN" or "" (nothing)
    public string Result { get; set; } = "";       // in words, for the screen
    public bool Include { get; set; }              // the person can untick a line

    // Used by the screen only
    public string DateText => Line.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    public string NumberText => Line.ChequeNumber?.ToString("D6") ?? "";
    public string AmountText => Line.AmountCents is long c ? Money.Format(c) : "";
    public bool CanApply => Action.Length > 0;
}
