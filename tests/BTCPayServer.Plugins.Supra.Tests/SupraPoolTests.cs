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

    [Fact]
    public async Task PoolReusesAddressForSameInvoice()
    {
        var store = new FakeStore(
            new SupraAddress { StoreId = "s1", Address = "0x" + new string('d', 64) },
            new SupraAddress { StoreId = "s1", Address = "0x" + new string('e', 64) });
        var pool = new SupraAddressPool(store, FakeRpc(100), NullLogger<SupraAddressPool>.Instance);

        var first = await pool.AllocateAsync("s1", "inv", CancellationToken.None);
        var again = await pool.AllocateAsync("s1", "inv", CancellationToken.None);
        Assert.Equal(first.Address, again.Address);
        Assert.Equal(1, store.Attempts);

        var other = await pool.AllocateAsync("s1", "inv2", CancellationToken.None);
        Assert.NotEqual(first.Address, other.Address);
        Assert.Equal(2, store.Attempts);
    }

    [Fact]
    public async Task PoolReturnsWinnerWhenConcurrentAllocationTookTheInvoice()
    {
        var store = new RacingStore();
        var pool = new SupraAddressPool(store, FakeRpc(100), NullLogger<SupraAddressPool>.Instance);

        var address = await pool.AllocateAsync("s1", "inv", CancellationToken.None);

        Assert.Equal(store.Winner.Address, address.Address);
        Assert.Equal(3, store.Attempts);
    }

    private sealed class FakeStore(params SupraAddress?[] results) : ISupraAddressStore
    {
        private readonly Dictionary<(string StoreId, string InvoiceId), SupraAddress> _allocated = new();

        public int Attempts { get; private set; }
        public long LastHeight { get; private set; }

        public Task<SupraAddress?> TryAllocateAsync(string storeId, string invoiceId, long startBlockHeight, CancellationToken ct)
        {
            LastHeight = startBlockHeight;
            Attempts++;
            var address = results[Math.Min(Attempts, results.Length) - 1];
            if (address is not null)
            {
                address.InvoiceId = invoiceId;
                _allocated[(storeId, invoiceId)] = address;
            }

            return Task.FromResult(address);
        }

        public Task<SupraAddress?> FindByInvoiceAsync(string storeId, string invoiceId, CancellationToken ct)
            => Task.FromResult(_allocated.GetValueOrDefault((storeId, invoiceId)));

        public Task<int> CountFreeAsync(string storeId, CancellationToken ct) => Task.FromResult(0);

        public Task<(int Imported, int Skipped)> ImportAsync(string storeId, IReadOnlyList<string> addresses, CancellationToken ct)
            => Task.FromResult((0, 0));
    }

    // Simulates the loser of a same-invoice race: the first lookup misses, every allocation fails,
    // but the winner's row exists by the post-loop lookup.
    private sealed class RacingStore : ISupraAddressStore
    {
        private int _lookups;

        public SupraAddress Winner { get; } = new()
        {
            StoreId = "s1", Address = "0x" + new string('f', 64), InvoiceId = "inv", StartBlockHeight = 100
        };

        public int Attempts { get; private set; }

        public Task<SupraAddress?> FindByInvoiceAsync(string storeId, string invoiceId, CancellationToken ct)
            => Task.FromResult(++_lookups > 1 ? Winner : null);

        public Task<SupraAddress?> TryAllocateAsync(string storeId, string invoiceId, long startBlockHeight, CancellationToken ct)
        {
            Attempts++;
            return Task.FromResult<SupraAddress?>(null);
        }

        public Task<int> CountFreeAsync(string storeId, CancellationToken ct) => Task.FromResult(0);

        public Task<(int Imported, int Skipped)> ImportAsync(string storeId, IReadOnlyList<string> addresses, CancellationToken ct)
            => Task.FromResult((0, 0));
    }
}
