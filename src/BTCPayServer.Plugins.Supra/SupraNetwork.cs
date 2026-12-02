namespace BTCPayServer.Plugins.Supra;

public class SupraNetwork : BTCPayNetworkBase
{
    public SupraNetwork()
    {
        CryptoCode = "SUPRA";
        DisplayName = "Supra";
        Divisibility = 8;
        CryptoImagePath = "Resources/supra.svg?v=2";
        DefaultRateRules =
        [
            "SUPRA_X = SUPRA_BTC * BTC_X",
            "SUPRA_BTC = supraoracle(SUPRA_BTC)"
        ];
    }
}
