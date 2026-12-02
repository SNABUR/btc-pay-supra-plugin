namespace BTCPayServer.Plugins.Supra.Services;

/// <summary>A Supra coin and its on-chain amount math.</summary>
public sealed record SupraAsset(string CoinType, int Divisibility)
{
    public static readonly SupraAsset Supra = new("0x1::supra_coin::SupraCoin", 8);

    /// <summary>
    /// Spike, the shop's token. Legacy coin with a paired FA; wallets move it with
    /// <c>0x1::supra_account::transfer_coins</c>, which emits <c>0x1::coin::CoinDeposit</c>.
    /// </summary>
    public static readonly SupraAsset Spike =
        new("0xfec116479f1fd3cb9732cc768e6061b0e45b178a610b9bc23c2143a6493e794::memecoins::SPIKE", 3);

    /// <summary>Raw base units in one whole coin.</summary>
    public decimal UnitsPerCoin
    {
        get
        {
            var units = 1m;
            for (var i = 0; i < Divisibility; i++)
                units *= 10m;
            return units;
        }
    }
}
