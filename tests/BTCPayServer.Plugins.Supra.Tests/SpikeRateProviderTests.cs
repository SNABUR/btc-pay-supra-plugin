using System.Net;
using System.Text;
using BTCPayServer.Plugins.Supra.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace BTCPayServer.Plugins.Supra.Tests;

public class SpikeRateProviderTests
{
    private const string Oracle = "0xe3948c9e3a24c51c4006ef2acc44606055117d021158f320062df099c4a94150::supra_oracle_storage";
    private static readonly long NowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private const decimal SpikeUsd = 19049698m / 1_000_000_000_000_000_000m;
    private const decimal BtcUsd = 59436650000000000000000m / 1_000_000_000_000_000_000m;

    private static SupraRpcClient Client(Func<HttpRequestMessage, string, HttpResponseMessage> respond)
        => new(new FakeFactory(new HttpClient(new FakeHandler(respond))),
            new SupraRpcOptions("https://rpc.test", Oracle),
            NullLogger<SupraRpcClient>.Instance);

    private static HttpResponseMessage Json(string json)
        => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static SpikeRateProvider Provider(SupraRpcClient client)
        => new(client, new SupraRpcOptions("https://rpc.test", Oracle));

    private static HttpResponseMessage Respond(HttpRequestMessage _, string body)
        => body.Contains("price_aggregator")
            ? Json("""{"result":["19049698",18]}""")
            : Json($$"""{"result":["59436650000000000000000",18,"{{NowMs}}","{{NowMs}}"]}""");

    [Fact]
    public async Task ReturnsSpikeBtcWithTheBuffer()
    {
        var provider = Provider(Client(Respond));
        var rates = await provider.GetRatesAsync(CancellationToken.None);

        var rate = Assert.Single(rates);
        Assert.Equal("SPIKE_BTC", rate.CurrencyPair.ToString());
        var expected = SpikeUsd / BtcUsd * 1.03m;
        Assert.InRange(rate.BidAsk.Bid, expected * 0.999m, expected * 1.001m);
    }

    [Fact]
    public async Task CachesTheRate()
    {
        var calls = 0;
        var provider = Provider(Client((req, body) =>
        {
            Interlocked.Increment(ref calls);
            return Respond(req, body);
        }));

        await provider.GetRatesAsync(CancellationToken.None);
        await provider.GetRatesAsync(CancellationToken.None);
        Assert.Equal(2, calls); // aggregator + BTC price once, then cached
    }

    [Fact]
    public async Task ReturnsNoRatesWhenTheAggregatorIsUnavailable()
    {
        var provider = Provider(Client((_, body) => body.Contains("price_aggregator")
            ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
            : Json($$"""{"result":["59436650000000000000000",18,"{{NowMs}}","{{NowMs}}"]}""")));

        Assert.Empty(await provider.GetRatesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ReturnsNoRatesForAZeroPrice()
    {
        var provider = Provider(Client((_, body) => body.Contains("price_aggregator")
            ? Json("""{"result":["0",18]}""")
            : Json($$"""{"result":["59436650000000000000000",18,"{{NowMs}}","{{NowMs}}"]}""")));

        Assert.Empty(await provider.GetRatesAsync(CancellationToken.None));
    }
}
