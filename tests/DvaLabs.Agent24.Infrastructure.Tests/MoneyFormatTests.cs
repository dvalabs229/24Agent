using DvaLabs.Agent24.Application.Common;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class MoneyFormatTests
{
    private const string Nbsp = " ";

    [Theory]
    [InlineData(1500, "XOF", $"1{Nbsp}500{Nbsp}FCFA")]
    [InlineData(1234567, "XOF", $"1{Nbsp}234{Nbsp}567{Nbsp}FCFA")]
    [InlineData(0, "XOF", $"0{Nbsp}FCFA")]
    [InlineData(750, "xaf", $"750{Nbsp}FCFA")]
    public void Currencies_without_decimals_show_none(int amount, string currency, string expected)
    {
        Assert.Equal(expected, MoneyFormat.Format(amount, currency));
    }

    [Fact]
    public void Other_currencies_show_two_decimals_with_a_comma()
    {
        Assert.Equal($"1{Nbsp}234,50{Nbsp}€", MoneyFormat.Format(1234.5m, "EUR"));
        Assert.Equal($"12,30{Nbsp}USD", MoneyFormat.Format(12.3m, "USD"));
    }
}
