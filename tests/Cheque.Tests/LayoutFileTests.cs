using System;
using System.Linq;
using Cheque.Core;
using Xunit;

public class LayoutFileTests
{
    [Fact]
    public void A_layout_survives_export_and_import()
    {
        var t = TemplateDefaults.Create(1);
        t.OffsetXMm = 3;                                   // printer shift: must not travel with the file
        t.Layout.DateBoxPitchMm = 7;
        t.Layout.Fields.First(f => f.Key == FieldKeys.Payee).X = 22;

        var (w, h, layout) = LayoutFile.Import(LayoutFile.Export(t));

        Assert.Equal(t.WidthMm, w);
        Assert.Equal(t.HeightMm, h);
        Assert.Equal(7, layout.DateBoxPitchMm);
        Assert.Equal(22, layout.Fields.First(f => f.Key == FieldKeys.Payee).X);
        Assert.Equal(t.Layout.Fields.Count, layout.Fields.Count);
        Assert.DoesNotContain("OffsetXMm", LayoutFile.Export(t));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("{\"Format\":\"something else\",\"Version\":1}")]
    public void Files_that_are_not_layouts_are_refused(string text)
        => Assert.Throws<InvalidOperationException>(() => LayoutFile.Import(text));

    [Fact]
    public void A_layout_from_a_different_version_is_refused()
    {
        var text = LayoutFile.Export(TemplateDefaults.Create(1)).Replace("\"Version\": 1", "\"Version\": 2");
        Assert.Throws<InvalidOperationException>(() => LayoutFile.Import(text));
    }
}
