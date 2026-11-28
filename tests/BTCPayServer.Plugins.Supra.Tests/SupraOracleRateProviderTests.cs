using System.Net;
using System.Text;
using BTCPayServer.Plugins.Supra.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace BTCPayServer.Plugins.Supra.Tests;

public class SupraOracleRateProviderTests
{
    private const string Oracle = "0xe3948c9e3a24c51c4006ef2acc44606055117d021158f320062df099c4a94150::supra_oracle_storage";
    private static readonly long NowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static SupraRpcClient Client(Func<HttpRequestMessage, string, HttpResponseMessage> respond)
        => new(new FakeFactory(new HttpClient(new FakeHandler(respond))),
            new SupraRpcOptions("https://rpc.test", Oracle),
            NullLogger<SupraRpcClient>.Instance);

    private static HttpResponseMessage Json(string json)
        => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static SupraOracleRateProvider Provider(SupraRpcClient client)
        => new(client, new SupraRpcOptions("https://rpc.test", Oracle));

    [Fact]
    public async Task ReturnsOneSupraBtcPairAndCachesIt()
    {
        var calls = 0;
        var client = Client((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return Json($$"""{"result":["116700000000000",18,"{{NowMs}}","{{NowMs}}"]}""");
        });

        var provider = Provider(client);
        var rates = await provider.GetRatesAsync(CancellationToken.None);
        Assert.Single(rates);
        Assert.Equal("SUPRA_BTC", rates[0].CurrencyPair.ToString());
        await provider.GetRatesAsync(CancellationToken.None);
        Assert.Equal(2, calls); // two views for the first query, none for the cached one
    }

    [Fact]
    public async Task ConcurrentCallsFetchOnlyOnce()
    {
        var calls = 0;
        var client = Client((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return Json($$"""{"result":["116700000000000",18,"{{NowMs}}","{{NowMs}}"]}""");
        });

        var provider = Provider(client);
        var results = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => provider.GetRatesAsync(CancellationToken.None)));
        Assert.All(results, r => Assert.Single(r));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ReturnsNoPairsWhenOracleIsUnavailable()
    {
        var provider = Provider(Client((_, _) => new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        Assert.Empty(await provider.GetRatesAsync(CancellationToken.None));
    }

    [Fact]
    public void RateSourceInfoIdMatchesNetworkRule()
    {
        var provider = Provider(Client((_, _) => Json("{}")));
        Assert.Equal("supraoracle", provider.RateSourceInfo.Id);
    }
}
