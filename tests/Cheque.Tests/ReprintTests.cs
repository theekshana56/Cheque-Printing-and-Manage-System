using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class ReprintTests
{
    private static readonly PrintOptions Crossed = new() { Crossing = CrossingStyles.AcPayee, CancelBearer = true };

    [Fact]
    public void Only_a_printed_cheque_can_be_reprinted_and_a_reason_is_needed()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();

        Assert.Throws<InvalidOperationException>(() => x.Cheques.LogReprint(id, "Epson", null, null, "Paper jam"));   // still a draft

        x.Cheques.MarkPrinted(id, "Epson", null, Crossed);
        Assert.Throws<InvalidOperationException>(() => x.Cheques.LogReprint(id, "Epson", null, null, "  "));          // no reason
        Assert.Throws<InvalidOperationException>(() => x.Cheques.LogReprint(id, "Epson", null, null, new string('a', 201)));

        var voided = x.NewDraft();
        x.Cheques.MarkPrinted(voided, "Epson", null);
        x.Cheques.Void(voided, "MISPRINT", null);
        Assert.Throws<InvalidOperationException>(() => x.Cheques.LogReprint(voided, "Epson", null, null, "Paper jam"));
    }

    [Fact]
    public void A_reprint_is_recorded_flagged_for_the_admin_and_not_counted_as_a_new_cheque()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();
        x.Cheques.MarkPrinted(id, "Epson", null, Crossed);

        var last = x.Cheques.LastPrintOptions(id);
        Assert.NotNull(last);
        Assert.Equal(CrossingStyles.AcPayee, last!.Crossing);
        Assert.True(last.CancelBearer);

        x.Cheques.LogReprint(id, "Epson", null, last, "Paper jammed, nothing printed");
        x.Cheques.LogReprint(id, "Epson", null, last, "Faint print");

        Assert.Equal("PRINTED", x.Cheques.Get(id)!.Status);
        using (var c = x.Open())
        {
            Assert.Equal(3, c.ExecuteScalar<int>("SELECT COUNT(*) FROM cheque_print WHERE cheque_id = @id AND kind = 'REAL'", new { id }));
            Assert.Equal("Faint print", c.ExecuteScalar<string>("SELECT reprint_reason FROM cheque_print ORDER BY id DESC LIMIT 1"));
            Assert.Equal("CHEQUE_REPRINTED", c.ExecuteScalar<string>("SELECT action FROM audit_log ORDER BY id DESC LIMIT 1"));
            Assert.Contains("reprint no. 2", c.ExecuteScalar<string>("SELECT details FROM audit_log ORDER BY id DESC LIMIT 1"));
            Assert.True(new AuditWriter(c).Verify().Ok);
        }

        var risky = new ActivityLogService(x.Open).Query(null, true, null);
        Assert.Equal(2, risky.Count(e => e.Sentence.Contains("reprint")));
        Assert.Contains(risky, e => e.Sentence.Contains("Paper jammed, nothing printed"));

        var today = new DashboardService(x.Open, "admin").Load(false);
        Assert.Equal(1, today.PrintedToday);
        Assert.Equal(125050L, today.PrintedTodayCents);      // the amount is not counted three times
    }
}
