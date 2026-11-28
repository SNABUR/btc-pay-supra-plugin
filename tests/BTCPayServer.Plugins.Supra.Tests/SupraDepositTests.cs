using System.Net;
using System.Text;
using BTCPayServer.Plugins.Supra.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace BTCPayServer.Plugins.Supra.Tests;

public class SupraDepositTests
{
    private const string Oracle = "0xe3948c9e3a24c51c4006ef2acc44606055117d021158f320062df099c4a94150::supra_oracle_storage";

    [Fact]
    public void MatcherSkipsOldAndCountsOnce()
    {
        var fetched = new[]
        {
            new SupraDeposit("0xaa", 99, 5m, 0),   // anterior a la asignación
            new SupraDeposit("0xbb", 101, 7m, 0),
            new SupraDeposit("0xbb", 101, 7m, 0),  // misma tx y evento: duplicado
            new SupraDeposit("0xcc", 102, 3m, 0)
        };
        var result = SupraDepositMatcher.NewDeposits(fetched, 100, new HashSet<string> { "0xcc:0" });
        Assert.Single(result);
        Assert.Equal("0xbb", result[0].TxHash);
    }

    [Fact]
    public void MatcherKeepsTwoDepositsFromTheSameTransaction()
    {
        var fetched = new[]
        {
            new SupraDeposit("0xdd", 100, 7m, 0),
            new SupraDeposit("0xdd", 100, 7m, 1)
        };
        var result = SupraDepositMatcher.NewDeposits(fetched, 100, new HashSet<string>());
        Assert.Equal(2, result.Count);
        Assert.NotEqual(SupraDepositMatcher.Key(result[0]), SupraDepositMatcher.Key(result[1]));
    }

    [Fact]
    public void MatcherWithoutStartHeightWatchesAll()
    {
        var fetched = new[] { new SupraDeposit("0xaa", 1, 5m, 0) };
        Assert.Single(SupraDepositMatcher.NewDeposits(fetched, 0, new HashSet<string>()));
    }

    [Fact]
    public void FeatureFlagsDetectFaMigration()
    {
        // 64 -> byte 8, bit 0 ; 65 -> byte 8, bit 1
        var flags = Convert.ToHexString(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0b0000_0011 }).ToLowerInvariant();
        Assert.True(SupraFeatureFlags.SupraMigratedToFungibleAsset(flags));
        Assert.True(SupraFeatureFlags.SupraMigratedToFungibleAsset("0x" + flags));
        Assert.False(SupraFeatureFlags.SupraMigratedToFungibleAsset(Convert.ToHexString(new byte[9]).ToLowerInvariant()));
        Assert.False(SupraFeatureFlags.SupraMigratedToFungibleAsset("0xbeffdcffffdeffdf640000ff1f"));
    }

    [Fact]
    public async Task ClientThrowsRateLimitedOn429()
    {
        var client = new SupraRpcClient(
            new FakeFactory(new HttpClient(new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.TooManyRequests)))),
            new SupraRpcOptions("https://rpc.test", Oracle), NullLogger<SupraRpcClient>.Instance);
        await Assert.ThrowsAsync<SupraRateLimitedException>(
            () => client.GetDepositsAsync("0x" + new string('d', 64), CancellationToken.None));
    }

    [Fact]
    public async Task GetDepositsAsyncReadsSuccessfulCoinDeposits()
    {
        const string address = "0xabc";
        var json = """
        [
          {
            "hash": "0x11",
            "status": "Success",
            "block_header": { "height": 500 },
            "output": { "Move": { "events": [
              { "type": "0x1::coin::CoinDeposit",
                "data": { "account": "0xabc", "amount": "700000000", "coin_type": "0x1::supra_coin::SupraCoin" } },
              { "type": "0x1::coin::CoinDeposit",
                "data": { "account": "0xabc", "amount": "700000000", "coin_type": "0x1::supra_coin::SupraCoin" } },
              { "type": "0x1::coin::CoinDeposit",
                "data": { "account": "0xdef", "amount": "900000000", "coin_type": "0x1::supra_coin::SupraCoin" } },
              { "type": "0x1::coin::CoinDeposit",
                "data": { "account": "0xabc", "amount": "100000000", "coin_type": "0x2::other::Other" } }
            ] } }
          },
          { "hash": "0x22", "status": "Failure", "block_header": { "height": 501 },
            "output": { "Move": { "events": [] } } },
          { "hash": "0x33", "status": "Success", "block_header": { "height": 502 } }
        ]
        """;
        var client = new SupraRpcClient(
            new FakeFactory(new HttpClient(new FakeHandler((_, _) =>
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }))),
            new SupraRpcOptions("https://rpc.test", Oracle), NullLogger<SupraRpcClient>.Instance);

        var deposits = await client.GetDepositsAsync(address, CancellationToken.None);

        Assert.Equal(2, deposits.Count);
        Assert.All(deposits, deposit =>
        {
            Assert.Equal("0x11", deposit.TxHash);
            Assert.Equal(500, deposit.BlockHeight);
            Assert.Equal(7m, deposit.Amount);
        });
        Assert.Equal(new[] { 0, 1 }, deposits.Select(d => d.EventIndex));
        Assert.NotEqual(SupraDepositMatcher.Key(deposits[0]), SupraDepositMatcher.Key(deposits[1]));
    }

    [Fact]
    public async Task GetDepositsAsyncReturnsEmptyWhenResponseIsNotAnArray()
    {
        var client = new SupraRpcClient(
            new FakeFactory(new HttpClient(new FakeHandler((_, _) =>
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") }))),
            new SupraRpcOptions("https://rpc.test", Oracle), NullLogger<SupraRpcClient>.Instance);

        Assert.Empty(await client.GetDepositsAsync("0xabc", CancellationToken.None));
    }
}
