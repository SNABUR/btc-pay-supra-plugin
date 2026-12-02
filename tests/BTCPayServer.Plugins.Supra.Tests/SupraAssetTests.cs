using BTCPayServer.Plugins.Supra.Services;

namespace BTCPayServer.Plugins.Supra.Tests;

public class SupraAssetTests
{
    [Fact]
    public void SupraHasEightDecimals()
    {
        Assert.Equal("0x1::supra_coin::SupraCoin", SupraAsset.Supra.CoinType);
        Assert.Equal(8, SupraAsset.Supra.Divisibility);
        Assert.Equal(100_000_000m, SupraAsset.Supra.UnitsPerCoin);
    }

    [Fact]
    public void SpikeHasThreeDecimals()
    {
        Assert.Equal("0xfec116479f1fd3cb9732cc768e6061b0e45b178a610b9bc23c2143a6493e794::memecoins::SPIKE",
            SupraAsset.Spike.CoinType);
        Assert.Equal(3, SupraAsset.Spike.Divisibility);
        Assert.Equal(1_000m, SupraAsset.Spike.UnitsPerCoin);
    }

    [Fact]
    public void ZeroDecimalsIsOneBaseUnitPerCoin()
        => Assert.Equal(1m, new SupraAsset("x", 0).UnitsPerCoin);
}
