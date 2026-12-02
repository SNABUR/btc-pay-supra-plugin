using System.Net;
using System.Text;
using BTCPayServer.Data;
using BTCPayServer.Logging;
using BTCPayServer.Payments;
using BTCPayServer.Plugins.Supra.Data;
using BTCPayServer.Plugins.Supra.Payments;
using BTCPayServer.Plugins.Supra.Services;
using BTCPayServer.Services.Invoices;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BTCPayServer.Plugins.Supra.Tests;

public class SpikePaymentMethodHandlerTests
{
    private const string Oracle = "0xe3948c9e3a24c51c4006ef2acc44606055117d021158f320062df099c4a94150::supra_oracle_storage";
    private static readonly string Addr = "0x" + new string('b', 64);

    [Fact]
    public async Task ConfigurePromptSetsTheSpikePromptAndReusesTheAddress()
    {
        var handler = NewHandler(new FakeStore(new SupraAddress { StoreId = "s1", Address = Addr }));
        var context = Context(handler, price: 1.5m);

        await handler.ConfigurePrompt(context);

        Assert.Equal("SPIKE", context.Prompt.Currency);
        Assert.Equal(0, context.Prompt.Divisibility);
        Assert.Equal(Addr, context.Prompt.Destination);
        Assert.Contains(Addr, context.TrackedDestinations);
        var details = Assert.IsType<SupraPaymentPromptDetails>(handler.ParsePaymentPromptDetails(context.Prompt.Details));
        Assert.Equal(Addr, details.Address);
        Assert.Equal(100, details.StartBlockHeight);
    }

    [Fact]
    public async Task InvoicesAboveTheCapDoNotOfferSpike()
    {
        var handler = NewHandler(new FakeStore(new SupraAddress { StoreId = "s1", Address = Addr }));
        var context = Context(handler, price: 49.99m);

        await Assert.ThrowsAsync<PaymentMethodUnavailableException>(() => handler.ConfigurePrompt(context));
    }

    [Fact]
    public async Task OnlyUsdInvoicesAreCappedInUsd()
    {
        var handler = NewHandler(new FakeStore(new SupraAddress { StoreId = "s1", Address = Addr }));
        var context = Context(handler, price: 1.5m, currency: "EUR");

        await Assert.ThrowsAsync<PaymentMethodUnavailableException>(() => handler.ConfigurePrompt(context));
    }

    private static PaymentMethodContext Context(IPaymentMethodHandler handler, decimal price, string currency = "USD")
        => new(new StoreData { Id = "s1" }, new StoreBlob(), new JObject(), handler,
            new InvoiceEntity { Id = "inv1", StoreId = "s1", Price = price, Currency = currency },
            new InvoiceLogs(), null!);

    private static SpikePaymentMethodHandler NewHandler(ISupraAddressStore store)
    {
        var rpc = new SupraRpcClient(
            new FakeFactory(new HttpClient(new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"header":{"height":100}}""", Encoding.UTF8, "application/json")
            }))),
            new SupraRpcOptions("https://rpc.test", Oracle),
            NullLogger<SupraRpcClient>.Instance);
        return new SpikePaymentMethodHandler(new SpikeNetwork(),
            new SupraAddressPool(store, rpc, NullLogger<SupraAddressPool>.Instance),
            new SpikeOptions(2m));
    }

    private sealed class FakeStore(params SupraAddress[] available) : ISupraAddressStore
    {
        private readonly List<SupraAddress> _available = [..available];
        private readonly Dictionary<(string StoreId, string InvoiceId), SupraAddress> _allocated = new();

        public Task<SupraAddress?> FindByInvoiceAsync(string storeId, string invoiceId, CancellationToken ct)
            => Task.FromResult(_allocated.GetValueOrDefault((storeId, invoiceId)));

        public Task<SupraAddress?> TryAllocateAsync(string storeId, string invoiceId, long startBlockHeight, CancellationToken ct)
        {
            var address = _available.FirstOrDefault();
            if (address is not null)
            {
                _available.Remove(address);
                address.InvoiceId = invoiceId;
                address.StartBlockHeight = startBlockHeight;
                _allocated[(storeId, invoiceId)] = address;
            }

            return Task.FromResult(address);
        }

        public Task<int> CountFreeAsync(string storeId, CancellationToken ct) => Task.FromResult(_available.Count);

        public Task<(int Imported, int Skipped)> ImportAsync(string storeId, IReadOnlyList<string> addresses, CancellationToken ct)
            => Task.FromResult((0, 0));
    }
}
