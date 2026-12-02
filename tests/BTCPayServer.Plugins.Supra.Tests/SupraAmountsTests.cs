using BTCPayServer.Plugins.Supra.Services;

namespace BTCPayServer.Plugins.Supra.Tests;

public class SupraAmountsTests
{
    [Theory]
    [InlineData("1", "100000000")]
    [InlineData("0.00000001", "1")]
    [InlineData("8937.12345678", "893712345678")]
    [InlineData("0.1", "10000000")]
    [InlineData("0", "0")]
    [InlineData("1.999999999", "199999999")] // below one base unit is truncated, never rounded up
    public void ToBaseUnitsConvertsSupraToEightDecimals(string amount, string expected)
    {
        Assert.Equal(expected, SupraAmounts.ToBaseUnits(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
    }
}
