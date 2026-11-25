using System;
using System.Linq;
using Cheque.Core;
using Xunit;

public class MicrClearBandTests
{
    [Fact]
    public void The_standard_layout_keeps_clear_of_the_bottom_strip()
    {
        var x = TestEnv.Create();
        x.Templates.Save(x.Templates.Get(x.Account));          // must not throw
    }

    [Fact]
    public void A_field_in_the_bottom_15_9_mm_is_refused()
    {
        var x = TestEnv.Create();
        var t = x.Templates.Get(x.Account);
        t.Layout.Fields.First(f => f.Key == FieldKeys.Payee).Y = 75;       // cheque is 88.9 mm high

        var ex = Assert.Throws<InvalidOperationException>(() => x.Templates.Save(t));
        Assert.Contains("MICR", ex.Message);
    }
}
