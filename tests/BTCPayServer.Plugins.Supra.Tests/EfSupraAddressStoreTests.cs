using System.Net;
using System.Text;
using BTCPayServer.Plugins.Supra.Data;
using BTCPayServer.Plugins.Supra.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BTCPayServer.Plugins.Supra.Tests;

/// <summary>
/// Integration test against a real PostgreSQL, skipped unless SUPRA_TEST_PG holds a connection string.
///
/// Run it with:
/// <code>
/// docker run -d --rm --name supra-test-pg -e POSTGRES_PASSWORD=pg -p 5433:5432 postgres:16
/// docker exec supra-test-pg psql -U postgres -c "CREATE DATABASE supra_test"
/// export SUPRA_TEST_PG="Host=127.0.0.1;Port=5433;Database=supra_test;Username=postgres;Password=pg"
/// dotnet test --filter EfSupraAddressStoreTests
/// </code>
/// The test creates the plugin schema with the real migrations and uses a fresh store id per run,
/// so it can run repeatedly against the same database.
/// </summary>
public class EfSupraAddressStoreTests
{
    private const string Oracle = "0xe3948c9e3a24c51c4006ef2acc44606055117d021158f320062df099c4a94150::supra_oracle_storage";
    private const string AddressA = "0x" + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string AddressB = "0x" + "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string AddressC = "0x" + "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";

    [Fact]
    public async Task StoreDedupesAllocatesAndNeverHandsOutTheSameAddressTwice()
    {
        var connectionString = Environment.GetEnvironmentVariable("SUPRA_TEST_PG");
        if (string.IsNullOrWhiteSpace(connectionString))
            return; // skipped: SUPRA_TEST_PG is not set

        var options = new DbContextOptionsBuilder<SupraDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        await using (var db = new SupraDbContext(options))
            await db.Database.MigrateAsync();

        var storeId = "store-" + Guid.NewGuid().ToString("N");
        var store = new EfSupraAddressStore(new Factory(options));
        var ct = CancellationToken.None;

        // Mixed case and a malformed line: duplicates are skipped, the bad one is not stored.
        var (imported, skipped) = await store.ImportAsync(storeId,
            new[] { AddressA, "  " + AddressA.ToUpperInvariant() + "  ", AddressB, AddressC, "0xbad" }, ct);
        Assert.Equal(3, imported);
        Assert.Equal(2, skipped);

        var pool = new SupraAddressPool(store, Rpc(1234), NullLogger<SupraAddressPool>.Instance);
        var first = await pool.AllocateAsync(storeId, "invoice-1", ct);
        Assert.Equal("invoice-1", first.InvoiceId);
        Assert.Equal(1234, first.StartBlockHeight);

        // The same invoice gets its address back instead of burning another one.
        var again = await pool.AllocateAsync(storeId, "invoice-1", ct);
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(2, await store.CountFreeAsync(storeId, ct));

        // Concurrent allocations race for the remaining free rows and must split them.
        var results = await Task.WhenAll(
            pool.AllocateAsync(storeId, "invoice-2", ct),
            pool.AllocateAsync(storeId, "invoice-3", ct));
        Assert.NotEqual(results[0].Id, results[1].Id);
        Assert.NotEqual(results[0].Address, results[1].Address);
        Assert.Equal(0, await store.CountFreeAsync(storeId, ct));
    }

    private static SupraRpcClient Rpc(long height)
        => new(new FakeFactory(new HttpClient(new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"{{\"header\":{{\"height\":{height}}}}}", Encoding.UTF8, "application/json")
            }))),
            new SupraRpcOptions("https://rpc.test", Oracle),
            NullLogger<SupraRpcClient>.Instance);

    private sealed class Factory(DbContextOptions<SupraDbContext> options) : IDbContextFactory<SupraDbContext>
    {
        public SupraDbContext CreateDbContext() => new(options);
    }
}
