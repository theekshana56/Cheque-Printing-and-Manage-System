using Cheque.Core;
using Cheque.Data;

// The Find window (like QuickBooks): payee, cheque number, date range, amount range, status
public class FindChequesTests
{
    private static (TestEnv X, long Small, long Big, long Other) Setup()
    {
        var x = TestEnv.Create();
        var other = x.Payees.Add(new Payee { Name = "Lanka Supplies" });
        var small = x.Cheques.CreateDraft(x.Book, x.Payee, 5_000_00, new DateTime(2026, 11, 2));
        var big = x.Cheques.CreateDraft(x.Book, x.Payee, 75_000_00, new DateTime(2026, 11, 20));
        var otherId = x.Cheques.CreateDraft(x.Book, other, 12_500_00, new DateTime(2026, 10, 15));
        return (x, small, big, otherId);
    }

    [Fact]
    public void Empty_boxes_find_everything()
        => Assert.Equal(3, Setup().X.Cheques.Find(new ChequeQuery()).Count);

    [Fact]
    public void Part_of_the_payee_name_is_enough()
    {
        var s = Setup();
        var found = s.X.Cheques.Find(new ChequeQuery { Payee = "lanka" });
        Assert.Equal(s.Other, Assert.Single(found).Id);
    }

    [Fact]
    public void Date_range_includes_both_days()
    {
        var s = Setup();
        var found = s.X.Cheques.Find(new ChequeQuery { From = new DateTime(2026, 11, 2), To = new DateTime(2026, 11, 20) });
        Assert.Equal(new[] { s.Big, s.Small }, found.Select(c => c.Id));      // newest date first
    }

    [Fact]
    public void Amount_range_and_payee_together()
    {
        var s = Setup();
        var found = s.X.Cheques.Find(new ChequeQuery { Payee = "ABC", MinCents = 10_000_00, MaxCents = 100_000_00 });
        Assert.Equal(s.Big, Assert.Single(found).Id);
    }

    [Fact]
    public void Cheque_number_with_or_without_leading_zeros()
    {
        var s = Setup();
        var number = s.X.Cheques.Get(s.Small)!.Number;
        Assert.Contains(s.X.Cheques.Find(new ChequeQuery { Number = number.ToString() }), c => c.Id == s.Small);
        Assert.Contains(s.X.Cheques.Find(new ChequeQuery { Number = number.ToString("D6") }), c => c.Id == s.Small);
    }

    [Fact]
    public void Status_filter()
    {
        var s = Setup();
        Assert.Equal(3, s.X.Cheques.Find(new ChequeQuery { Status = "DRAFT" }).Count);
        Assert.Empty(s.X.Cheques.Find(new ChequeQuery { Status = "VOID" }));
    }
}
