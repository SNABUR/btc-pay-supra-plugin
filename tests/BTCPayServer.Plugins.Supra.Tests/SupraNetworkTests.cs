namespace BTCPayServer.Plugins.Supra.Tests;

public class SupraNetworkTests
{
    [Fact]
    public void SupraNetworkIsConfigured()
    {
        var network = new SupraNetwork();
        Assert.Equal("SUPRA", network.CryptoCode);
        Assert.Equal("Supra", network.DisplayName);
        // Quoted in whole SUPRA; the chain itself has 8 decimals.
        Assert.Equal(0, network.Divisibility);
        Assert.Contains("SUPRA_X = SUPRA_BTC * BTC_X", network.DefaultRateRules);
        Assert.Contains("SUPRA_BTC = supraoracle(SUPRA_BTC)", network.DefaultRateRules);
    }
}
