using Cheque.Core;
using Xunit;

public class AmountInWordsTests
{
    [Theory]
    [InlineData(125050, "One Thousand Two Hundred and Fifty Rupees and Fifty Cents Only")]
    [InlineData(100, "One Rupee Only")]
    [InlineData(105, "One Rupee and Five Cents Only")]
    [InlineData(50, "Fifty Cents Only")]
    [InlineData(10100, "One Hundred and One Rupees Only")]
    [InlineData(100500, "One Thousand and Five Rupees Only")]
    [InlineData(100000000, "One Million Rupees Only")]
    [InlineData(1234567800, "Twelve Million Three Hundred and Forty-Five Thousand Six Hundred and Seventy-Eight Rupees Only")]
    [InlineData(2100, "Twenty-One Rupees Only")]
    public void Amount_is_written_in_words(long cents, string expected)
        => Assert.Equal(expected, AmountInWords.English(cents));

    [Fact]
    public void Money_is_formatted_and_typed_amounts_are_checked()
    {
        Assert.Equal("1,250.50", Money.Format(125050));

        Assert.True(Money.TryParseCents("1,250.50", out var a));
        Assert.Equal(125050, a);
        Assert.True(Money.TryParseCents("100", out var b));
        Assert.Equal(10000, b);

        Assert.False(Money.TryParseCents("0", out _));
        Assert.False(Money.TryParseCents("-5", out _));
        Assert.False(Money.TryParseCents("10.505", out _));
        Assert.False(Money.TryParseCents("abc", out _));
        Assert.False(Money.TryParseCents("", out _));
    }
}