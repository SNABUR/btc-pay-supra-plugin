namespace BTCPayServer.Plugins.Supra;

/// <summary>
/// Spike (the shop token) as a BTCPay currency. Dormant by default: the store has to enable it,
/// and the invoice cap in <see cref="Services.SpikeOptions"/> keeps it off normal carts.
/// </summary>
public class SpikeNetwork : BTCPayNetworkBase
{
    public SpikeNetwork()
    {
        CryptoCode = "SPIKE";
        DisplayName = "Spike";
        // Quoted in whole SPIKE: ~52.5 billion of them are one dollar today.
        Divisibility = 0;
        CryptoImagePath = "Resources/spike.png";
        DefaultRateRules =
        [
            "SPIKE_X = SPIKE_BTC * BTC_X",
            "SPIKE_BTC = spikeamm(SPIKE_BTC)"
        ];
    }
}
