using System;
using System.Threading;
using System.Threading.Tasks;
using BTCPayServer.Rating;
using BTCPayServer.Services.Rates;

namespace BTCPayServer.Plugins.Supra.Services;

/// <summary>
/// SPIKE/BTC from Hoglet's on-chain price aggregator (AMM TWAP + Supra Oracle SUPRA/USD).
/// A small buffer protects the merchant from the TWAP lagging a thin pool.
/// </summary>
public class SpikeRateProvider(SupraRpcClient client, SupraRpcOptions options) : IRateProvider
{
    private const decimal PriceBuffer = 1.03m;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);
    private static readonly PairRate[] NoRates = [];
    private readonly SemaphoreSlim _lock = new(1, 1);
    private CacheEntry _entry;

    private sealed record CacheEntry(PairRate[] Rates, DateTimeOffset ExpiresAt);

    public RateSourceInfo RateSourceInfo => new("spikeamm", "Spike price aggregator", options.RpcUrl);

    public async Task<PairRate[]> GetRatesAsync(CancellationToken cancellationToken)
    {
        if (TryGetCached(out var cached))
            return cached;

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (TryGetCached(out cached))
                return cached;

            var value = await client.GetSpikeBtcAsync(cancellationToken);
            var rates = value is null or <= 0
                ? NoRates
                : [new PairRate(CurrencyPair.Parse("SPIKE_BTC"), new BidAsk(value.Value * PriceBuffer))];
            Volatile.Write(ref _entry, new CacheEntry(rates, DateTimeOffset.UtcNow + CacheDuration));
            return rates;
        }
        finally
        {
            _lock.Release();
        }
    }

    private bool TryGetCached(out PairRate[] rates)
    {
        var entry = Volatile.Read(ref _entry);
        rates = entry?.Rates ?? NoRates;
        return entry is not null && DateTimeOffset.UtcNow < entry.ExpiresAt;
    }
}
