using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class TemplateServiceTests
{
    [Fact]
    public void An_account_without_a_saved_layout_gets_the_default()
    {
        var x = TestEnv.Create();
        var t = x.Templates.Get(x.Account);

        Assert.Equal(0L, t.Id);
        Assert.Equal(new[] { "date", "payee", "words", "words2", "amount", "crossing", "bearer" },
              t.Layout.Fields.Select(f => f.Key).ToArray());
    }

    [Fact]
    public void A_saved_layout_is_read_back_and_saving_again_updates_the_same_row()
    {
        var x = TestEnv.Create();
        var t = x.Templates.Get(x.Account);
        t.OffsetXMm = 2.5;
        t.Layout.Fields[1].X = 40;
        t.Layout.DateSpaced = true;
        x.Templates.Save(t);

        var back = x.Templates.Get(x.Account);
        Assert.Equal(2.5, back.OffsetXMm);
        Assert.Equal(40, back.Layout.Fields[1].X);
        Assert.True(back.Layout.DateSpaced);

        back.WidthMm = 210;
        x.Templates.Save(back);

        using var c = x.Open();
        Assert.Equal(1L, c.ExecuteScalar<long>("SELECT COUNT(*) FROM cheque_template"));
        Assert.Equal(210, x.Templates.Get(x.Account).WidthMm);
    }

    [Fact]
    public void Layouts_that_would_print_outside_the_cheque_are_rejected()
    {
        var x = TestEnv.Create();

        void Rejects(Action<ChequeTemplate> change)
        {
            var t = x.Templates.Get(x.Account);
            change(t);
            Assert.Throws<InvalidOperationException>(() => x.Templates.Save(t));
        }

        Rejects(t => t.Layout.Fields[0].X = 190);             // 190 + 45 is wider than the cheque
        Rejects(t => t.Layout.Fields[0].FontSize = 3);
        Rejects(t => t.WidthMm = 50);
        Rejects(t => t.OffsetXMm = 30);
        Rejects(t => t.Layout.DateFormat = "yyyy");
    }

    [Fact]
    public void Saving_a_layout_is_logged_and_the_chain_stays_valid()
    {
        var x = TestEnv.Create();
        x.Templates.Save(x.Templates.Get(x.Account));

        using var c = x.Open();
        Assert.Equal("TEMPLATE_SAVED", c.ExecuteScalar<string>("SELECT action FROM audit_log ORDER BY id DESC LIMIT 1"));
        Assert.True(new AuditWriter(c).Verify().Ok);
    }
}

public class ChequePrintTextTests
{
    [Theory]
    [InlineData("dd/MM/yyyy", false, "19/11/2026")]
    [InlineData("ddMMyyyy", false, "19112026")]
    [InlineData("ddMMyyyy", true, "1 9 1 1 2 0 2 6")]
    public void The_date_is_formatted_for_the_cheque(string format, bool spaced, string expected)
        => Assert.Equal(expected, ChequePrintText.FormatDate(
               "2026-11-19", new TemplateLayout { DateFormat = format, DateSpaced = spaced }));

    [Fact]
    public void Amount_words_payee_and_crossing_text_follow_the_layout()
    {
        var layout = TemplateDefaults.Create(1).Layout;
        var cheque = new ChequeRow { PayeeName = "ABC Traders", AmountCents = 125050, ChequeDate = "2026-11-19" };
        string Text(string key) => ChequePrintText.For(layout.Fields.First(f => f.Key == key), cheque, layout);

        Assert.Equal("**1,250.50**", Text(FieldKeys.Amount));
        layout.AmountStars = false;
        Assert.Equal("1,250.50", Text(FieldKeys.Amount));

        Assert.Equal("**One Thousand Two Hundred and Fifty Rupees and Fifty Cents Only**", Text(FieldKeys.Words));
        Assert.Equal("**ABC Traders**", Text(FieldKeys.Payee));
        Assert.Equal("A/C PAYEE ONLY", Text(FieldKeys.Crossing));
    }
}