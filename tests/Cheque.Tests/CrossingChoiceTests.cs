using System;
using Cheque.Core;
using Xunit;

// The crossing (A/C Payee Only and the others) is chosen on the cheque leaf while the cheque is written
public class CrossingChoiceTests
{
    private static readonly DateTime Today = DateTime.Today;

    [Fact]
    public void A_new_cheque_keeps_the_crossing_chosen_on_the_leaf()
    {
        var x = TestEnv.Create();
        var crossed = x.Cheques.CreateDraft(x.Book, x.Payee, 125050, Today, crossing: CrossingStyles.AcPayeeNotNegotiable);
        Assert.Equal(CrossingStyles.AcPayeeNotNegotiable, x.Cheques.Get(crossed)!.Crossing);
        Assert.Null(x.Cheques.Get(x.NewDraft())!.Crossing);              // not chosen: the layout's usual crossing
    }

    [Fact]
    public void The_crossing_of_a_draft_can_be_changed_and_unknown_ones_are_refused()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();
        x.Cheques.SetCrossing(id, CrossingStyles.None);
        Assert.Equal(CrossingStyles.None, x.Cheques.Get(id)!.Crossing);
        x.Cheques.SetCrossing(id, null);
        Assert.Null(x.Cheques.Get(id)!.Crossing);

        Assert.Throws<ArgumentException>(() => x.Cheques.SetCrossing(id, "Sideways"));
        Assert.Throws<ArgumentException>(() => x.Cheques.CreateDraft(x.Book, x.Payee, 1000, Today, crossing: "Sideways"));
    }
}
