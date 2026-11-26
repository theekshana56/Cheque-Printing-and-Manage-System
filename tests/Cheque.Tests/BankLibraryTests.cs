using System;
using System.Linq;
using Cheque.Core;
using Xunit;

public class BankLibraryTests
{
    [Fact]
    public void The_measured_bank_is_in_the_list_and_names_are_not_repeated()
    {
        Assert.Contains(BankLibrary.MeasuredBank, BankLibrary.Banks);
        Assert.Equal(BankLibrary.Banks.Length, BankLibrary.Banks.Distinct().Count());
    }

    [Fact]
    public void Every_bank_gets_its_own_safe_file_name()
    {
        var names = BankLibrary.Banks.Select(BankLibrary.FileName).ToList();

        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(names, n => Assert.Matches("^[A-Za-z0-9]+\\.cqlayout$", n));
        Assert.Equal("PeoplesBank.cqlayout", BankLibrary.FileName("People's Bank"));
    }

    [Fact]
    public void Every_banks_layout_is_valid_and_can_be_saved()
    {
        var x = TestEnv.Create();
        foreach (var bank in BankLibrary.Banks)
        {
            var t = BankLibrary.Create(bank, x.Account);
            var ex = Record.Exception(() => x.Templates.Save(t));
            Assert.True(ex == null, bank + ": " + ex?.Message);
        }
    }

    [Fact]
    public void Sampath_is_the_standard_layout_and_Union_Bank_sits_lower_on_the_leaf()
    {
        double Y(ChequeTemplate t, string key) => t.Layout.Fields.First(f => f.Key == key).Y;

        var sampath = BankLibrary.Create("Sampath Bank", 1);
        var union = BankLibrary.Create("Union Bank", 1);

        Assert.Equal(TemplateDefaults.Create(1).Layout.Fields.First(f => f.Key == FieldKeys.Payee).Y, Y(sampath, FieldKeys.Payee));
        Assert.True(Y(union, FieldKeys.Payee) > Y(sampath, FieldKeys.Payee) + 4);
    }

    [Theory]
    [InlineData("Sampath bank", "Sampath Bank")]
    [InlineData("Commercial Bank", "Commercial Bank of Ceylon")]
    [InlineData("PEOPLE'S BANK", "People's Bank")]
    [InlineData("Pan Asia Bank", "Pan Asia Bank")]
    [InlineData("Pan Asia Bank (First Class)", "Pan Asia Bank (First Class)")]
    [InlineData("pan asia bank (first class) - Colombo", "Pan Asia Bank (First Class)")]
    public void An_accounts_bank_name_finds_its_bank_in_the_list(string name, string expected)
        => Assert.Equal(expected, BankLibrary.Match(name));

    [Fact]
    public void The_standard_Sampath_layout_has_the_values_set_from_test_prints()
    {
        var fields = TemplateDefaults.Create(1).Layout.Fields.ToDictionary(f => f.Key);

        void Is(string key, double x, double y, double width, double size)
        {
            Assert.Equal(x, fields[key].X, 1);
            Assert.Equal(y, fields[key].Y, 1);
            Assert.Equal(width, fields[key].Width, 1);
            Assert.Equal(size, fields[key].FontSize, 1);
            Assert.True(fields[key].Bold, key + " should be bold");
        }

        Is(FieldKeys.Date, 120.5, 8.5, 50.4, 14);
        Is(FieldKeys.Payee, 15, 23, 110, 12);
        Is(FieldKeys.Words, 18.5, 32.5, 91.8, 12);
        Is(FieldKeys.Words2, 9, 41.5, 101.1, 12);
        Is(FieldKeys.Amount, 123.8, 37, 45.2, 14);
        Is(FieldKeys.Crossing, 0, 0, 31.6, 8.5);
        Is(FieldKeys.Bearer, 140, 22.5, 13.1, 11);
    }

    [Fact]
    public void An_unknown_bank_name_finds_nothing()
        => Assert.Null(BankLibrary.Match("Some Other Bank"));

    [Fact]
    public void Banks_read_from_a_picture_are_marked_so()
    {
        Assert.Equal("measured on a real leaf", BankLibrary.Status("Sampath Bank"));
        Assert.Equal("from a sample picture, check it", BankLibrary.Status("Seylan Bank"));
        Assert.Equal("standard, not measured", BankLibrary.Status("Habib Bank"));
    }
}
