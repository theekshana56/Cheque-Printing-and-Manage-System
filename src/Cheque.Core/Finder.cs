using System.Globalization;
using System.Text.RegularExpressions;

namespace Cheque.Core;

// The Find window: one box that searches cheques, payees, planned payments and bank accounts at once.
// Everything is kept in memory, so each key press is answered in a millisecond or two.

public static class FindKinds
{
    public const string Cheque = "CHEQUE";
    public const string Payee = "PAYEE";
    public const string Plan = "PLAN";
    public const string Account = "ACCOUNT";

    // The order groups are shown in when they score the same
    public static readonly string[] Order = { Payee, Cheque, Plan, Account };

    public static string Label(string kind) => kind switch
    {
        Cheque => "Cheques",
        Payee => "Payees",
        Plan => "Planned payments",
        _ => "Bank accounts"
    };
}

// One thing that can be found
public class FindEntry
{
    public string Kind { get; set; } = FindKinds.Cheque;
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string? Status { get; set; }          // cheques: DRAFT, PRINTED, VOID; others: ACTIVE, INACTIVE, STOPPED
    public int? Number { get; set; }             // cheque number
    public long? AmountCents { get; set; }
    public DateTime? Date { get; set; }          // cheque date, next due date, or a payee's last cheque
    public long? PayeeId { get; set; }
    public long? BankAccountId { get; set; }
    public string Words { get; set; } = "";      // everything searchable, in lower case (see Finder.Words)
    public string TitleWords { get; set; } = "";

    // Used by the screens only
    public string Key => Kind + ":" + Id;
    public string AmountText => AmountCents is long c && c > 0 ? $"{Money.Currency} {Money.Format(c)}" : "";
    public string StatusText => Status switch
    {
        "DRAFT" => "Draft",
        "PRINTED" => "Printed",
        "VOID" => "Void",
        "INACTIVE" => "Inactive",
        "STOPPED" => "Stopped",
        _ => ""
    };
    public string Icon => Kind switch
    {
        FindKinds.Cheque => "",
        FindKinds.Payee => "",
        FindKinds.Plan => "",
        _ => ""
    };
}

// What the person typed, understood
public class FindQuery
{
    public List<string> Words { get; } = new();
    public List<(long Value, string Digits)> Numbers { get; } = new();   // a cheque number, an amount or part of one
    public long? MinCents { get; set; }
    public long? MaxCents { get; set; }
    public HashSet<string> Statuses { get; } = new();
    public HashSet<string> Kinds { get; } = new();
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public List<string> Understood { get; } = new();    // shown under the box: "Void", "November 2026", "Over LKR 50,000.00"

    public bool IsEmpty => Words.Count == 0 && Numbers.Count == 0 && MinCents == null && MaxCents == null &&
                           Statuses.Count == 0 && Kinds.Count == 0 && From == null;
}

public class FindGroup
{
    public string Kind { get; set; } = "";
    public string Label => FindKinds.Label(Kind);
    public int Total { get; set; }
    public List<FindEntry> Hits { get; set; } = new();
    public int BestScore { get; set; }
}

public class FindResult
{
    public List<FindGroup> Groups { get; } = new();
    public int Total => Groups.Sum(g => g.Total);
}

public static class Finder
{
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    private static readonly string[][] MonthNames =
    {
        new[] { "jan", "january" }, new[] { "feb", "february" }, new[] { "mar", "march" }, new[] { "apr", "april" },
        new[] { "may" }, new[] { "jun", "june" }, new[] { "jul", "july" }, new[] { "aug", "august" },
        new[] { "sep", "sept", "september" }, new[] { "oct", "october" }, new[] { "nov", "november" }, new[] { "dec", "december" }
    };

    private static readonly Regex Amount = new(@"^(\d[\d,]*(?:\.\d{1,2})?)(k|m)?$", RegexOptions.Compiled);
    private static readonly Regex Compare = new(@"^(>=|<=|>|<)(.+)$", RegexOptions.Compiled);
    private static readonly Regex Range = new(@"^(\d[\d,.]*[km]?)-(\d[\d,.]*[km]?)$", RegexOptions.Compiled);
    private static readonly Regex IsoDay = new(@"^(\d{4})-(\d{1,2})-(\d{1,2})$", RegexOptions.Compiled);
    private static readonly Regex IsoMonth = new(@"^(\d{4})-(\d{1,2})$", RegexOptions.Compiled);
    private static readonly Regex LocalDay = new(@"^(\d{1,2})[/.](\d{1,2})[/.](\d{4})$", RegexOptions.Compiled);
    private static readonly Regex Year = new(@"^(19|20)\d{2}$", RegexOptions.Compiled);

    // Lower case, single spaces: what Words and TitleWords hold
    public static string Words(params string?[] parts)
        => " " + string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)))
                       .ToLower(En).Replace('•', ' ') + " ";

    // literal: every word is plain text (no status, date or amount words). Used when the smart reading finds nothing,
    // so a payee called "May Traders" can still be found.
    public static FindQuery Parse(string? text, DateTime today, bool literal = false)
    {
        var q = new FindQuery();
        today = today.Date;
        var tokens = (text ?? "").ToLower(En).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                                 .Select(t => t.Trim('"', '\'', '(', ')', ';')).Where(t => t.Length > 0).ToList();

        // "> 50000" typed with a space is the same as ">50000"
        for (var i = 0; i < tokens.Count - 1; i++)
            if (tokens[i] is ">" or ">=" or "<" or "<=")
            {
                tokens[i] += tokens[i + 1];
                tokens.RemoveAt(i + 1);
            }

        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            var next = i + 1 < tokens.Count ? tokens[i + 1] : null;

            if (literal)
            {
                if (Amount.IsMatch(t) && TryAmount(t, out var n)) q.Numbers.Add((n, t.Replace(",", "")));
                else q.Words.Add(t);
                continue;
            }

            // Status words
            var status = t switch
            {
                "void" or "voided" or "cancelled" or "canceled" or "spoiled" => "VOID",
                "printed" => "PRINTED",
                "draft" or "drafts" or "unprinted" => "DRAFT",
                _ => null
            };
            if (status != null)
            {
                if (q.Statuses.Add(status)) q.Understood.Add(status == "VOID" ? "Void" : status == "PRINTED" ? "Printed" : "Draft");
                continue;
            }

            // What kind of thing
            var kind = t switch
            {
                "cheque" or "cheques" or "chq" => FindKinds.Cheque,
                "payee" or "payees" => FindKinds.Payee,
                "plan" or "plans" or "planned" => FindKinds.Plan,
                _ => null
            };
            if (kind != null)
            {
                if (q.Kinds.Add(kind)) q.Understood.Add(FindKinds.Label(kind));
                continue;
            }

            // Dates
            if (t == "today") { SetDates(q, today, today, "Today"); continue; }
            if (t == "yesterday") { SetDates(q, today.AddDays(-1), today.AddDays(-1), "Yesterday"); continue; }
            if ((t == "this" || t == "last") && next is "week" or "month" or "year")
            {
                var last = t == "last";
                if (next == "week")
                {
                    var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7)).AddDays(last ? -7 : 0);
                    SetDates(q, monday, monday.AddDays(6), last ? "Last week" : "This week");
                }
                else if (next == "month")
                {
                    var first = new DateTime(today.Year, today.Month, 1).AddMonths(last ? -1 : 0);
                    SetDates(q, first, first.AddMonths(1).AddDays(-1), first.ToString("MMMM yyyy", En));
                }
                else
                {
                    var y = today.Year - (last ? 1 : 0);
                    SetDates(q, new DateTime(y, 1, 1), new DateTime(y, 12, 31), y.ToString(En));
                }
                i++;
                continue;
            }
            var month = Array.FindIndex(MonthNames, names => names.Contains(t));
            if (month >= 0)
            {
                var y = today.Year;
                if (next != null && Year.IsMatch(next)) { y = int.Parse(next, En); i++; }
                var first = new DateTime(y, month + 1, 1);
                SetDates(q, first, first.AddMonths(1).AddDays(-1), first.ToString("MMMM yyyy", En));
                continue;
            }
            if (TryIsoDay(t, out var day) || TryLocalDay(t, out day))
            {
                SetDates(q, day, day, day.ToString("d MMM yyyy", En));
                continue;
            }
            var iso = IsoMonth.Match(t);
            if (iso.Success && int.TryParse(iso.Groups[2].Value, out var mm) && mm is >= 1 and <= 12)
            {
                var first = new DateTime(int.Parse(iso.Groups[1].Value, En), mm, 1);
                SetDates(q, first, first.AddMonths(1).AddDays(-1), first.ToString("MMMM yyyy", En));
                continue;
            }

            // Amount ranges: >50000, <=10k, 10000-20000, "over 50000", "under 5k"
            if ((t is "over" or "above" or "under" or "below") && next != null && TryAmount(next, out var limit))
            {
                if (t is "over" or "above") SetMin(q, limit + 1); else SetMax(q, limit - 1);
                i++;
                continue;
            }
            var cmp = Compare.Match(t);
            if (cmp.Success && TryAmount(cmp.Groups[2].Value, out var c))
            {
                switch (cmp.Groups[1].Value)
                {
                    case ">": SetMin(q, c + 1); break;
                    case ">=": SetMin(q, c); break;
                    case "<": SetMax(q, c - 1); break;
                    default: SetMax(q, c); break;
                }
                continue;
            }
            var range = Range.Match(t);
            if (range.Success && TryAmount(range.Groups[1].Value, out var lo) && TryAmount(range.Groups[2].Value, out var hi))
            {
                if (lo > hi) (lo, hi) = (hi, lo);
                SetMin(q, lo);
                SetMax(q, hi);
                continue;
            }

            // A plain number: a cheque number, an amount, or part of an account number
            var amount = Amount.Match(t);
            if (amount.Success && TryAmount(t, out var cents))
            {
                var digits = amount.Groups[2].Success ? (cents / 100).ToString(En) : t.Replace(",", "");
                q.Numbers.Add((cents, digits));
                continue;
            }

            q.Words.Add(t);
        }
        return q;
    }

    public static FindResult Search(IReadOnlyList<FindEntry> entries, FindQuery q, int perGroup = 5,
                                    ICollection<string>? showAll = null)
    {
        var result = new FindResult();
        if (q.IsEmpty) return result;

        var hits = new Dictionary<string, List<(FindEntry Entry, int Score)>>();
        foreach (var e in entries)
        {
            var score = Score(e, q);
            if (score < 0) continue;
            if (!hits.TryGetValue(e.Kind, out var list)) hits[e.Kind] = list = new();
            list.Add((e, score));
        }

        foreach (var (kind, list) in hits)
        {
            var take = showAll != null && showAll.Contains(kind) ? 500 : perGroup;
            var sorted = list.OrderByDescending(h => h.Score)
                             .ThenByDescending(h => h.Entry.Date ?? DateTime.MinValue)
                             .ThenBy(h => h.Entry.Title, StringComparer.OrdinalIgnoreCase)
                             .ToList();
            result.Groups.Add(new FindGroup
            {
                Kind = kind,
                Total = list.Count,
                BestScore = sorted[0].Score,
                Hits = sorted.Take(take).Select(h => h.Entry).ToList()
            });
        }

        result.Groups.Sort((a, b) => a.BestScore != b.BestScore
            ? b.BestScore.CompareTo(a.BestScore)
            : Array.IndexOf(FindKinds.Order, a.Kind).CompareTo(Array.IndexOf(FindKinds.Order, b.Kind)));
        return result;
    }

    // -1: does not match. Otherwise higher is better.
    public static int Score(FindEntry e, FindQuery q)
    {
        if (q.Kinds.Count > 0 && !q.Kinds.Contains(e.Kind)) return -1;
        if (q.Statuses.Count > 0 && !(e.Kind == FindKinds.Cheque && e.Status != null && q.Statuses.Contains(e.Status))) return -1;

        if (q.From is DateTime from)
        {
            if (e.Kind is not (FindKinds.Cheque or FindKinds.Plan) || e.Date is not DateTime d) return -1;
            if (d.Date < from || d.Date > (q.To ?? from)) return -1;
        }

        if (q.MinCents != null || q.MaxCents != null)
        {
            if (e.AmountCents is not long a || a <= 0) return -1;
            if (q.MinCents is long min && a < min) return -1;
            if (q.MaxCents is long max && a > max) return -1;
        }

        var score = 1;
        foreach (var w in q.Words)
        {
            if (e.TitleWords.StartsWith(" " + w, StringComparison.Ordinal)) score += 40;
            else if (e.TitleWords.Contains(" " + w, StringComparison.Ordinal)) score += 30;
            else if (e.Words.Contains(" " + w, StringComparison.Ordinal)) score += 15;
            else if (e.Words.Contains(w, StringComparison.Ordinal)) score += 5;
            else return -1;
        }

        foreach (var (value, digits) in q.Numbers)
        {
            if (e.Number is int n && digits.Length <= 9 && long.TryParse(digits, NumberStyles.None, En, out var asNumber) && n == asNumber)
                score += 100;
            else if (e.AmountCents == value)
                score += 60;
            else if (e.Words.Contains(digits, StringComparison.Ordinal))
                score += 10;
            else return -1;
        }

        if (e.Status is "INACTIVE" or "STOPPED") score -= 5;
        return Math.Max(score, 0);
    }

    private static void SetDates(FindQuery q, DateTime from, DateTime to, string label)
    {
        q.From = from;
        q.To = to;
        q.Understood.Add(label);
    }

    private static void SetMin(FindQuery q, long cents)
    {
        q.MinCents = Math.Max(cents, 0);
        q.Understood.Add($"From {Money.Currency} {Money.Format(q.MinCents.Value)}");
    }

    private static void SetMax(FindQuery q, long cents)
    {
        q.MaxCents = Math.Max(cents, 0);
        q.Understood.Add($"Up to {Money.Currency} {Money.Format(q.MaxCents.Value)}");
    }

    // "25,000", "25000.50", "50k", "1.5m" -> cents
    public static bool TryAmount(string text, out long cents)
    {
        cents = 0;
        var m = Amount.Match(text.Trim().ToLower(En));
        if (!m.Success) return false;
        if (!decimal.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.AllowDecimalPoint, En, out var d)) return false;
        if (m.Groups[2].Value == "k") d *= 1_000m;
        if (m.Groups[2].Value == "m") d *= 1_000_000m;
        if (d > 100_000_000_000m) return false;
        cents = (long)Math.Round(d * 100m);
        return true;
    }

    private static bool TryIsoDay(string t, out DateTime day)
    {
        day = default;
        var m = IsoDay.Match(t);
        return m.Success && DateTime.TryParseExact(
            $"{m.Groups[1].Value}-{int.Parse(m.Groups[2].Value, En):D2}-{int.Parse(m.Groups[3].Value, En):D2}",
            "yyyy-MM-dd", En, DateTimeStyles.None, out day);
    }

    // 26/11/2026 or 26.11.2026: day first, as written in Sri Lanka
    private static bool TryLocalDay(string t, out DateTime day)
    {
        day = default;
        var m = LocalDay.Match(t);
        return m.Success && DateTime.TryParseExact(
            $"{m.Groups[3].Value}-{int.Parse(m.Groups[2].Value, En):D2}-{int.Parse(m.Groups[1].Value, En):D2}",
            "yyyy-MM-dd", En, DateTimeStyles.None, out day);
    }
}
