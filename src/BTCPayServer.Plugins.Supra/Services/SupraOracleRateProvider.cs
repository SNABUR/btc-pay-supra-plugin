using System;
using System.Threading;
using System.Threading.Tasks;
using BTCPayServer.Rating;
using BTCPayServer.Services.Rates;

namespace BTCPayServer.Plugins.Supra.Services;

public class SupraOracleRateProvider(SupraRpcClient client, SupraRpcOptions options) : IRateProvider
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);
    private static readonly PairRate[] NoRates = [];
    private readonly SemaphoreSlim _lock = new(1, 1);
    private CacheEntry _entry;

    // Immutable entry so the fast path reads one atomic field instead of a rates slot plus a timestamp.
    private sealed record CacheEntry(PairRate[] Rates, DateTimeOffset ExpiresAt);

    public RateSourceInfo RateSourceInfo => new("supraoracle", "Supra Oracle", options.RpcUrl);

    public async Task<PairRate[]> GetRatesAsync(CancellationToken cancellationToken)
    {
        if (TryGetCached(out var cached))
            return cached;

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (TryGetCached(out cached))
                return cached;

            var value = await client.GetSupraBtcAsync(cancellationToken);
            var rates = value is null
                ? NoRates
                : [new PairRate(CurrencyPair.Parse("SUPRA_BTC"), new BidAsk(value.Value))];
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
