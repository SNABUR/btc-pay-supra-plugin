namespace BTCPayServer.Plugins.Supra;

public class SupraNetwork : BTCPayNetworkBase
{
    public SupraNetwork()
    {
        CryptoCode = "SUPRA";
        DisplayName = "Supra";
        // Quote whole SUPRA: at today's price an invoice is thousands of coins and
        // 8924.72736227 is just noise. BTCPay rounds dues up, so this never underpays.
        // The chain still has 8 decimals; payments are parsed in base units (SupraAmounts).
        Divisibility = 0;
        CryptoImagePath = "Resources/supra.svg?v=2";
        DefaultRateRules =
        [
            "SUPRA_X = SUPRA_BTC * BTC_X",
            "SUPRA_BTC = supraoracle(SUPRA_BTC)"
        ];
    }
}
