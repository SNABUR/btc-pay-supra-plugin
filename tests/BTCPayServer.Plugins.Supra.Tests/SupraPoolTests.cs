using System.Net;
using System.Text;
using BTCPayServer.Payments;
using BTCPayServer.Plugins.Supra.Data;
using BTCPayServer.Plugins.Supra.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace BTCPayServer.Plugins.Supra.Tests;

public class SupraPoolTests
{
    private const string Oracle = "0xe3948c9e3a24c51c4006ef2acc44606055117d021158f320062df099c4a94150::supra_oracle_storage";

    private static SupraRpcClient FakeRpc(long height)
        => new(new FakeFactory(new HttpClient(new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"{{\"header\":{{\"height\":{height}}}}}", Encoding.UTF8, "application/json")
            }))),
            new SupraRpcOptions("https://rpc.test", Oracle),
            NullLogger<SupraRpcClient>.Instance);

    [Fact]
    public void ParserNormalizesAndDedupes()
    {
        var list = SupraAddressParser.Parse($"0x{new string('a', 64)}\n\n  0x{new string('A', 64)}  \n");
        Assert.Single(list);
        Assert.Equal("0x" + new string('a', 64), list[0]);
    }

    [Fact]
    public void ParserRejectsBadAddress()
    {
        var ex = Assert.Throws<FormatException>(() => SupraAddressParser.Parse("0x123"));
        Assert.Contains("0x123", ex.Message);
    }

    [Fact]
    public void ParserNamesEveryInvalidLine()
    {
        var ex = Assert.Throws<FormatException>(() =>
            SupraAddressParser.Parse($"0x{new string('a', 64)}\n0x1\n0x{new string('g', 64)}"));
        Assert.Contains("0x1", ex.Message);
        Assert.Contains(new string('g', 64), ex.Message);
    }

    [Fact]
    public async Task PoolRetriesOnConflict()
    {
        var store = new FakeStore(null, null, new SupraAddress
        {
            StoreId = "s1", Address = "0x" + new string('b', 64), InvoiceId = "inv", StartBlockHeight = 100
        });
        var pool = new SupraAddressPool(store, FakeRpc(100), NullLogger<SupraAddressPool>.Instance);
        var address = await pool.AllocateAsync("s1", "inv", CancellationToken.None);
        Assert.Equal(3, store.Attempts);
        Assert.Equal("inv", address.InvoiceId);
    }

    [Fact]
    public async Task PoolThrowsWhenExhausted()
    {
        var pool = new SupraAddressPool(new FakeStore(null, null, null), FakeRpc(100), NullLogger<SupraAddressPool>.Instance);
        await Assert.ThrowsAsync<PaymentMethodUnavailableException>(
            () => pool.AllocateAsync("s1", "inv", CancellationToken.None));
    }

    [Fact]
    public async Task PoolAllocatesFromHeightZeroWhenRpcFails()
    {
        var store = new FakeStore(new SupraAddress { StoreId = "s1", Address = "0x" + new string('c', 64) });
        var pool = new SupraAddressPool(store, FakeRpc(0), NullLogger<SupraAddressPool>.Instance);
        var address = await pool.AllocateAsync("s1", "inv", CancellationToken.None);
        Assert.Equal("0x" + new string('c', 64), address.Address);
        Assert.Equal(0, store.LastHeight);
    }

    private sealed class FakeStore(params SupraAddress?[] results) : ISupraAddressStore
    {
        public int Attempts { get; private set; }
        public long LastHeight { get; private set; }

        public Task<SupraAddress?> TryAllocateAsync(string storeId, string invoiceId, long startBlockHeight, CancellationToken ct)
        {
            LastHeight = startBlockHeight;
            Attempts++;
            return Task.FromResult(results[Math.Min(Attempts, results.Length) - 1]);
        }

        public Task<int> CountFreeAsync(string storeId, CancellationToken ct) => Task.FromResult(0);

        public Task<(int Imported, int Skipped)> ImportAsync(string storeId, IReadOnlyList<string> addresses, CancellationToken ct)
            => Task.FromResult((0, 0));
    }
}
