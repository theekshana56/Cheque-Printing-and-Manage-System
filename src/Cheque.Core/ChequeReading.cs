using System.Globalization;
using System.Text.RegularExpressions;

namespace Cheque.Core;

// What was read from a photo of a cheque that was written by hand (the person checks it before saving)
public class ChequeReading
{
    public int? Number { get; set; }
    public string? Payee { get; set; }
    public long? AmountCents { get; set; }
    public DateTime? Date { get; set; }

    public bool IsEmpty => Number == null && Payee == null && AmountCents == null && Date == null;

    // "number, amount and date" — what was found, for the message on the screen
    public string FoundText => string.Join(", ", new[]
    {
        Number != null ? "the cheque number" : null,
        Payee != null ? "the payee" : null,
        AmountCents != null ? "the amount" : null,
        Date != null ? "the date" : null
    }.Where(s => s != null));
}

// Picks the cheque's details out of the plain text that offline text recognition (OCR) found on the photo.
// OCR is good at printed numbers and weak at handwriting, so anything it cannot find is left empty.
public static class ChequeTextParser
{
    private static readonly Regex SixDigits = new(@"(?<!\d)\d{6}(?!\d)", RegexOptions.Compiled);
    private static readonly Regex DateParts = new(@"(?<!\d)(\d{1,2})\s*[/\-.]\s*(\d{1,2})\s*[/\-.]\s*(\d{4}|\d{2})(?!\d)", RegexOptions.Compiled);
    private static readonly Regex MoneyPattern = new(@"(?<![\d,.])(\d{1,3}(?:,\d{3})+|\d{1,10})[.,](\d{2})(?![\d])", RegexOptions.Compiled);
    private static readonly Regex PayLine = new(@"^\W*pay\b[\s:.\-]*(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static ChequeReading Parse(string? text, int? firstNumber = null, int? lastNumber = null, DateTime? today = null)
    {
        var reading = new ChequeReading();
        if (string.IsNullOrWhiteSpace(text)) return reading;
        var now = (today ?? DateTime.Today).Date;
        var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

        // Date: "19/11/2026", "19-11-26", or the eight digits of a boxed date ("1 9 1 1 2 0 2 6")
        foreach (Match m in DateParts.Matches(text))
            if (MakeDate(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, now) is DateTime d) { reading.Date = d; break; }
        if (reading.Date == null)
        {
            foreach (var line in lines)
            {
                var digits = Regex.Replace(line, @"(?<=\d)\s+(?=\d)", "");
                foreach (Match m in Regex.Matches(digits, @"(?<!\d)(\d{2})(\d{2})(\d{4})(?!\d)"))
                    if (MakeDate(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, now) is DateTime d) { reading.Date = d; break; }
                if (reading.Date != null) break;
            }
        }

        // Cheque number: six digits, preferably within the book's numbers (the MICR line at the bottom starts with it)
        var sixes = SixDigits.Matches(text).Select(m => int.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
        if (firstNumber != null && lastNumber != null)
            reading.Number = sixes.Where(n => n >= firstNumber && n <= lastNumber).Select(n => (int?)n).FirstOrDefault();
        else
            reading.Number = sixes.Where(n => n > 0).Select(n => (int?)n).FirstOrDefault();

        // Amount: the largest money-looking number (with cents), not part of a date
        long best = 0;
        foreach (Match m in MoneyPattern.Matches(text))
        {
            var value = m.Groups[1].Value.Replace(",", "") + "." + m.Groups[2].Value;
            if (Money.TryParseCents(value, out var cents) && cents > best) best = cents;
        }
        if (best > 0) reading.AmountCents = best;

        // Payee: the words after "Pay" (and before "or bearer")
        for (var i = 0; i < lines.Count; i++)
        {
            var m = PayLine.Match(lines[i]);
            if (!m.Success) continue;
            var name = CleanName(m.Groups[1].Value);
            if (name.Length < 2 && i + 1 < lines.Count) name = CleanName(lines[i + 1]);
            if (name.Length >= 2) reading.Payee = name;
            break;
        }
        return reading;
    }

    private static string CleanName(string s)
    {
        s = Regex.Replace(s, @"(?i)\bor\s+bearer\b.*$", "");
        s = s.Replace("*", "").Replace("_", " ").Trim(' ', '.', ':', '-', '=');
        return Regex.Replace(s, @"\s{2,}", " ");
    }

    private static DateTime? MakeDate(string day, string month, string year, DateTime today)
    {
        if (!int.TryParse(day, out var d) || !int.TryParse(month, out var m) || !int.TryParse(year, out var y)) return null;
        if (y < 100) y += 2000;
        if (m < 1 || m > 12 || d < 1 || d > DateTime.DaysInMonth(Math.Clamp(y, 1, 9999), m)) return null;
        var date = new DateTime(y, m, d);
        // A cheque date is close to today: within the last year or the next year
        return date >= today.AddYears(-1) && date <= today.AddYears(1) ? date : null;
    }
}
