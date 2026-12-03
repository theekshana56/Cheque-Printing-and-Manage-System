using System;
using System.Linq;
using Cheque.Core;
using Xunit;

// Items the person adds to a layout: data fields, text boxes, pictures, lines and boxes
public class CustomFieldTests
{
    // A 1 x 1 pixel PNG
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private static TemplateField Add(ChequeTemplate t, string kind, Action<TemplateField>? change = null)
    {
        var f = CustomFields.Create(kind, t);
        if (kind == FieldKinds.Image) f.ImageData = Png;
        change?.Invoke(f);
        t.Layout.Fields.Add(f);
        return f;
    }

    [Fact]
    public void A_data_field_prints_the_chosen_detail_of_the_cheque()
    {
        var t = TemplateDefaults.Create(1);
        var cheque = new ChequeRow { Number = 101, InvoiceRef = "INV-4521", Memo = "Rent for May", PayeeName = "ABC Traders",
                                     AmountCents = 125050, ChequeDate = "2026-11-19", CreatedBy = "nimal" };
        var f = Add(t, FieldKinds.Data);
        string Shows(string source) { f.Source = source; return ChequePrintText.For(f, cheque, t.Layout); }

        Assert.Equal("INV-4521", Shows("invoice"));
        Assert.Equal("000101", Shows("number"));
        Assert.Equal("Rent for May", Shows("memo"));
        Assert.Equal("1,250.50", Shows("amount"));
        Assert.Equal("19/11/2026", Shows("date"));
        Assert.Equal("nimal", Shows("preparedBy"));

        ChequePrintText.CompanyName = "C-Range (Pvt) Ltd";
        Assert.Equal("C-Range (Pvt) Ltd", Shows("company"));
        Assert.Equal("", Shows("nothing like this"));
    }

    [Fact]
    public void A_text_box_prints_its_own_words_and_shapes_print_no_text()
    {
        var t = TemplateDefaults.Create(1);
        var text = Add(t, FieldKinds.Text, f => f.Text = "Valid for\r\n3 months");
        var box = Add(t, FieldKinds.Box);

        Assert.Equal("Valid for\n3 months", ChequePrintText.For(text, new ChequeRow(), t.Layout));
        Assert.Equal("", ChequePrintText.For(box, new ChequeRow(), t.Layout));
        Assert.Equal("Text: Valid for 3 months", CustomFields.AutoLabel(text));
    }

    [Fact]
    public void New_items_are_placed_where_they_are_allowed()
    {
        var t = TemplateDefaults.Create(1);
        foreach (var kind in FieldKinds.All) Add(t, kind);
        Assert.Null(CustomFields.Problem(t));
    }

    [Fact]
    public void Items_may_not_cover_the_payee_amount_or_date_nor_the_MICR_band()
    {
        var t = TemplateDefaults.Create(1);
        var f = Add(t, FieldKinds.Text);

        f.X = 20; f.Y = 24;                                    // on top of the payee
        Assert.Contains("payee", CustomFields.Problem(t));

        f.X = 10; f.Y = 70;                                    // in the bottom strip kept for the MICR line
        Assert.Contains("MICR", CustomFields.Problem(t));

        f.Y = 52; f.X = 160;                                   // runs off the right edge
        Assert.NotNull(CustomFields.Problem(t));

        f.Enabled = false;                                     // an item that is not printed is not checked
        Assert.Null(CustomFields.Problem(t));
    }

    [Fact]
    public void A_box_may_frame_the_amount_but_not_cut_across_it()
    {
        var t = TemplateDefaults.Create(1);
        var box = Add(t, FieldKinds.Box, f => { f.X = 122; f.Y = 35; f.Width = 49; f.Height = 10; });
        Assert.Null(CustomFields.Problem(t));

        box.Height = 4;                                        // now its bottom edge runs through the figures
        Assert.NotNull(CustomFields.Problem(t));
    }

    [Fact]
    public void Pictures_must_be_real_and_small()
    {
        var t = TemplateDefaults.Create(1);
        var picture = Add(t, FieldKinds.Image);
        Assert.Null(CustomFields.Problem(t));

        picture.ImageData = Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 });
        Assert.NotNull(CustomFields.Problem(t));

        var big = new byte[CustomFields.MaxImageBytes + 1];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 }.CopyTo(big, 0);
        picture.ImageData = Convert.ToBase64String(big);
        Assert.Contains("too big", CustomFields.Problem(t));
    }

    [Fact]
    public void A_layout_has_at_most_twenty_added_items()
    {
        var t = TemplateDefaults.Create(1);
        for (var i = 0; i < CustomFields.MaxItems; i++) Add(t, FieldKinds.Line);
        Assert.Null(CustomFields.Problem(t));

        Add(t, FieldKinds.Line);
        Assert.NotNull(CustomFields.Problem(t));
    }

    [Fact]
    public void Added_items_are_saved_and_read_back()
    {
        var x = TestEnv.Create();
        var t = x.Templates.Get(x.Account);
        Add(t, FieldKinds.Data, f => f.Source = "number");
        Add(t, FieldKinds.Image);
        x.Templates.Save(t);

        var back = x.Templates.Get(x.Account).Layout.Fields.Where(FieldKinds.IsCustom).ToList();
        Assert.Equal(2, back.Count);
        Assert.Equal("number", back[0].Source);
        Assert.Equal(Png, back[1].ImageData);
        Assert.True(back[1].Height > 0);
    }

    [Fact]
    public void Saving_refuses_an_item_on_top_of_the_amount()
    {
        var x = TestEnv.Create();
        var t = x.Templates.Get(x.Account);
        Add(t, FieldKinds.Data, f => { f.X = 125; f.Y = 37; f.Width = 40; });
        Assert.Throws<InvalidOperationException>(() => x.Templates.Save(t));
    }

    [Fact]
    public void A_layout_with_added_items_travels_as_a_version_2_file()
    {
        var t = TemplateDefaults.Create(1);
        Assert.Contains("\"Version\": 1", LayoutFile.Export(t));

        Add(t, FieldKinds.Text, f => f.Text = "Thank you");
        var text = LayoutFile.Export(t);
        Assert.Contains("\"Version\": 2", text);

        var (_, _, layout) = LayoutFile.Import(text);
        Assert.Equal("Thank you", layout.Fields.Single(FieldKinds.IsCustom).Text);
    }
}
