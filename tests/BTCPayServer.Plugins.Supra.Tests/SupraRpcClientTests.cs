using System.Net;
using System.Text;
using BTCPayServer.Plugins.Supra.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace BTCPayServer.Plugins.Supra.Tests;

public class SupraRpcClientTests
{
    private const string Oracle = "0xe3948c9e3a24c51c4006ef2acc44606055117d021158f320062df099c4a94150::supra_oracle_storage";
    private static readonly long NowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static SupraRpcClient Client(Func<HttpRequestMessage, string, HttpResponseMessage> respond)
        => new(new FakeFactory(new HttpClient(new FakeHandler(respond))),
            new SupraRpcOptions("https://rpc.test", Oracle),
            NullLogger<SupraRpcClient>.Instance);

    private static HttpResponseMessage Json(string json)
        => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task GetSupraBtcAsync_DividesSupraUsdByBtcUsd()
    {
        var client = Client((req, body) =>
        {
            var pair = body.Contains("\"arguments\":[500]") ? 500 : 0;
            var price = pair == 500 ? "116700000000000" : "59436650000000000000000";
            return Json($$"""{"result":["{{price}}",18,"{{NowMs}}","{{NowMs}}"]}""");
        });
        var result = await client.GetSupraBtcAsync(CancellationToken.None);
        Assert.NotNull(result);
        Assert.InRange(result!.Value, 0.0001167m / 59436.65m * 0.999m, 0.0001167m / 59436.65m * 1.001m);
    }

    [Fact]
    public async Task GetSupraBtcAsync_ReturnsNullWhenPriceIsStale()
    {
        var stale = NowMs - (long)TimeSpan.FromMinutes(6).TotalMilliseconds;
        var client = Client((_, _) => Json($$"""{"result":["116700000000000",18,"{{stale}}","{{stale}}"]}"""));
        Assert.Null(await client.GetSupraBtcAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetSupraBtcAsync_ReturnsNullWhenHttpFails()
    {
        var client = Client((_, _) => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        Assert.Null(await client.GetSupraBtcAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetSupraBtcAsync_ReturnsNullWhenResultIsMalformed()
    {
        var client = Client((_, _) => Json("""{"result":[]}"""));
        Assert.Null(await client.GetSupraBtcAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetSupraBtcAsync_ReturnsNullWhenBodyIsNotJson()
    {
        var client = Client((_, _) => Json("not json"));
        Assert.Null(await client.GetSupraBtcAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetSupraBtcAsync_ReturnsNullWhenTimestampIsOutOfRange()
    {
        var client = Client((_, _) => Json("""{"result":["116700000000000",18,"999999999999999","999999999999999"]}"""));
        Assert.Null(await client.GetSupraBtcAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetSupraBtcAsync_ReturnsNullWhenTimestampIsInTheFuture()
    {
        var future = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeMilliseconds();
        var client = Client((_, _) => Json($$"""{"result":["116700000000000",18,"{{future}}","{{future}}"]}"""));
        Assert.Null(await client.GetSupraBtcAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetSupraBtcAsync_DoesNotFetchBtcWhenSupraPriceFails()
    {
        var calls = 0;
        var client = Client((_, _) =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });
        Assert.Null(await client.GetSupraBtcAsync(CancellationToken.None));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task GetBlockHeightAsync_ReadsHeaderHeight()
    {
        var client = Client((_, _) => Json("""{"header":{"height":60349632}}"""));
        Assert.Equal(60349632, await client.GetBlockHeightAsync(CancellationToken.None));
    }
}

public class FakeHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        return respond(request, body);
    }
}

public class FakeFactory(HttpClient client) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => client;
}
