using Cheque.Core;
using Cheque.Data;
using Dapper;
using Xunit;

public class DateBoxTests
{
    [Fact]
    public void Each_date_digit_gets_its_own_box()
    {
        var layout = new TemplateLayout { DateBoxPitchMm = 8 };
        Assert.Equal(new[] { "1", "9", "1", "1", "2", "0", "2", "6" },
                     ChequePrintText.DateBoxes("2026-11-19", layout));
    }

    [Fact]
    public void When_20_is_already_printed_the_first_two_year_boxes_stay_empty()
    {
        var layout = new TemplateLayout { DateBoxPitchMm = 8, DateSkipCentury = true };
        Assert.Equal(new[] { "1", "9", "1", "1", "", "", "2", "6" },
                     ChequePrintText.DateBoxes("2026-11-19", layout));
    }
}

public class CrossingTests
{
    [Theory]
    [InlineData("None", "")]
    [InlineData("LinesOnly", "")]
    [InlineData("AcPayee", "A/C PAYEE ONLY")]
    [InlineData("AcPayeeNotNegotiable", "A/C PAYEE ONLY - NOT NEGOTIABLE")]
    public void The_crossing_words_follow_the_chosen_style(string style, string expected)
    {
        var layout = TemplateDefaults.Create(1).Layout;
        var field = layout.Fields.First(f => f.Key == FieldKeys.Crossing);

        Assert.Equal(expected, ChequePrintText.For(field, new ChequeRow(), layout,
                                                   new PrintOptions { Crossing = style }));
    }

    [Fact]
    public void The_default_layout_is_a_standard_7_by_3_point_5_inch_cheque_crossed_A_C_payee()
    {
        var t = TemplateDefaults.Create(1);
        Assert.Equal(177.8, t.WidthMm);
        Assert.Equal(88.9, t.HeightMm);
        Assert.Equal(CrossingStyles.AcPayee, t.Layout.DefaultCrossing);
        Assert.Contains(t.Layout.Fields, f => f.Key == FieldKeys.Bearer);
    }
}

public class CrossingStorageTests
{
    [Fact]
    public void Date_box_and_crossing_settings_are_validated_and_saved()
    {
        var x = TestEnv.Create();
        var t = x.Templates.Get(x.Account);

        t.Layout.DateBoxPitchMm = 20;                                       // too wide
        Assert.Throws<InvalidOperationException>(() => x.Templates.Save(t));

        t.Layout.DateBoxPitchMm = 7.5;
        t.Layout.Fields.First(f => f.Key == FieldKeys.Date).X = 100;       // 8 boxes of 7.5 mm must fit
        t.Layout.DefaultCrossing = "Nonsense";
        Assert.Throws<InvalidOperationException>(() => x.Templates.Save(t));

        t.Layout.DefaultCrossing = CrossingStyles.AcPayeeNotNegotiable;
        t.Layout.DateSkipCentury = true;
        x.Templates.Save(t);

        var back = x.Templates.Get(x.Account);
        Assert.Equal(7.5, back.Layout.DateBoxPitchMm);
        Assert.True(back.Layout.DateSkipCentury);
        Assert.Equal(CrossingStyles.AcPayeeNotNegotiable, back.Layout.DefaultCrossing);
    }

    [Fact]
    public void The_crossing_chosen_for_a_print_is_recorded_and_logged()
    {
        var x = TestEnv.Create();
        var id = x.NewDraft();

        x.Cheques.MarkPrinted(id, "Epson", null,
            new PrintOptions { Crossing = CrossingStyles.AcPayeeNotNegotiable, CancelBearer = true });

        using var c = x.Open();
        Assert.Equal("AcPayeeNotNegotiable",
            c.ExecuteScalar<string>("SELECT crossing FROM cheque_print WHERE cheque_id = @id AND kind = 'REAL'", new { id }));
        Assert.Equal(1L,
            c.ExecuteScalar<long>("SELECT bearer_cancelled FROM cheque_print WHERE cheque_id = @id AND kind = 'REAL'", new { id }));
        Assert.Contains("Not Negotiable",
            c.ExecuteScalar<string>("SELECT details FROM audit_log WHERE action = 'CHEQUE_PRINTED' ORDER BY id DESC LIMIT 1"));
    }
}