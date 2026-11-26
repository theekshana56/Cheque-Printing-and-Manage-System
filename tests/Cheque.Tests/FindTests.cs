using Cheque.Core;
using Cheque.Data;
using Xunit;

public class FindTests
{
    private static readonly DateTime Today = new(2026, 11, 26);     // a Thursday

    private static FindEntry Cheque(long id, int number, string payee, long cents, string status = "PRINTED") => new()
    {
        Kind = FindKinds.Cheque, Id = id, Number = number, Title = payee, AmountCents = cents,
        Date = Today, Status = status,
        TitleWords = Finder.Words(payee), Words = Finder.Words(payee, number.ToString("D6"), "Commercial Bank")
    };

    private static FindEntry Payee(long id, string name) => new()
    {
        Kind = FindKinds.Payee, Id = id, Title = name, Status = "ACTIVE",
        TitleWords = Finder.Words(name), Words = Finder.Words(name)
    };

    [Fact]
    public void Find_understands_status_dates_amounts_and_numbers()
    {
        var q = Finder.Parse("abc void nov >50k", Today);
        Assert.Equal(new[] { "abc" }, q.Words);
        Assert.Contains("VOID", q.Statuses);
        Assert.Equal(new DateTime(2026, 11, 1), q.From);
        Assert.Equal(new DateTime(2026, 11, 30), q.To);
        Assert.Equal(5_000_001, q.MinCents);

        var range = Finder.Parse("10,000-20000", Today);
        Assert.Equal(1_000_000, range.MinCents);
        Assert.Equal(2_000_000, range.MaxCents);

        var lastWeek = Finder.Parse("last week", Today);
        Assert.Equal(new DateTime(2026, 11, 16), lastWeek.From);
        Assert.Equal(new DateTime(2026, 11, 22), lastWeek.To);

        Assert.Equal(Today, Finder.Parse("26/11/2026", Today).From);
        Assert.Equal(Today, Finder.Parse("2026-11-26", Today).From);
        Assert.Equal(2_499_901, Finder.Parse("> 24999", Today).MinCents);   // more than 24,999.00

        var number = Finder.Parse("000123", Today);
        Assert.Single(number.Numbers);
        Assert.Equal("000123", number.Numbers[0].Digits);

        // Read as plain words when asked
        Assert.Equal(new[] { "may", "void" }, Finder.Parse("may void", Today, literal: true).Words);
    }

    [Fact]
    public void Find_puts_the_best_match_first()
    {
        var entries = new List<FindEntry>
        {
            Cheque(1, 123, "ABC Traders", 2_500_000),
            Cheque(2, 124, "XYZ Ltd", 12_300),             // 123.00: the amount matches "123"
            Cheque(3, 200, "ABC Traders", 100_000, "VOID"),
            Payee(10, "ABC Traders"),
        };

        // A cheque number beats an amount
        var byNumber = Finder.Search(entries, Finder.Parse("123", Today));
        Assert.Equal(FindKinds.Cheque, byNumber.Groups[0].Kind);
        Assert.Equal(new long[] { 1, 2 }, byNumber.Groups[0].Hits.Select(h => h.Id));

        // A name finds the payee first, then their cheques
        var byName = Finder.Search(entries, Finder.Parse("abc", Today));
        Assert.Equal(FindKinds.Payee, byName.Groups[0].Kind);
        Assert.Equal(2, byName.Groups.Single(g => g.Kind == FindKinds.Cheque).Total);

        // Status and amount narrow it down
        var voids = Finder.Search(entries, Finder.Parse("abc void", Today));
        Assert.Equal(3, Assert.Single(Assert.Single(voids.Groups).Hits).Id);
        var big = Finder.Search(entries, Finder.Parse(">20000", Today));
        Assert.Equal(1, Assert.Single(Assert.Single(big.Groups).Hits).Id);

        Assert.Equal(0, Finder.Search(entries, Finder.Parse("nothing like this", Today)).Total);
    }

    [Fact]
    public void Find_loads_everything_and_remembers_recent_searches()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft(250_000);
        var svc = new FindService(x.Open, "accountant");

        var all = svc.LoadAll();
        Assert.Contains(all, e => e.Kind == FindKinds.Cheque && e.Id == id && e.Number == 101 && e.Status == "DRAFT");
        Assert.Contains(all, e => e.Kind == FindKinds.Payee && e.Title == "ABC Traders");
        Assert.Contains(all, e => e.Kind == FindKinds.Account && e.Title == "Commercial Bank");
        Assert.Equal(FindKinds.Cheque, Finder.Search(all, Finder.Parse("101", DateTime.Today)).Groups[0].Kind);

        svc.Remember("abc", "CHEQUE:" + id);
        svc.Remember("xyz", null);
        svc.Remember("ABC", null);
        Assert.Equal(new[] { "ABC", "xyz" }, svc.RecentSearches());
        Assert.Equal(new[] { "CHEQUE:" + id }, svc.RecentItems());
    }
}
