using System;
using System.Linq;
using Xunit;

// Going back and forward through the cheques of one bank account on the cheque leaf
public class ChequeBrowseTests
{
    [Fact]
    public void The_cheques_of_an_account_come_in_the_order_they_were_written()
    {
        var x = TestEnv.Create();
        var first = x.NewDraft();
        var second = x.NewDraft();
        var third = x.NewDraft();
        var account = x.Cheques.Get(first)!.BankAccountId;

        var list = x.Cheques.ForAccount(account);
        Assert.Equal(new[] { first, second, third }, list.Select(c => c.Id).ToArray());
        Assert.Empty(x.Cheques.ForAccount(account + 999));
    }
}
