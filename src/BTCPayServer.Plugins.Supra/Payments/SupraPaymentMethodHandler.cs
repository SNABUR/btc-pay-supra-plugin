using System;
using System.Threading;
using System.Threading.Tasks;
using BTCPayServer.Data;
using BTCPayServer.Payments;
using BTCPayServer.Plugins.Supra.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BTCPayServer.Plugins.Supra.Payments;

public class SupraPaymentMethodHandler(SupraNetwork network, SupraAddressPool pool) : IPaymentMethodHandler
{
    public JsonSerializer Serializer { get; } = BlobSerializer.CreateSerializer().Serializer;
    public PaymentMethodId PaymentMethodId { get; } = PaymentTypes.CHAIN.GetPaymentMethodId(network.CryptoCode);

    public Task BeforeFetchingRates(PaymentMethodContext context)
    {
        context.Prompt.Currency = network.CryptoCode;
        context.Prompt.Divisibility = network.Divisibility;
        return Task.CompletedTask;
    }

    public async Task ConfigurePrompt(PaymentMethodContext context)
    {
        var details = await PreparePromptAsync(context.Store.Id, context.InvoiceEntity.Id, CancellationToken.None);
        context.Prompt.Currency = network.CryptoCode;
        context.Prompt.Divisibility = network.Divisibility;
        context.Prompt.Destination = details.Address;
        context.Prompt.Details = JObject.FromObject(details, Serializer);
        context.TrackedDestinations.Add(details.Address);
    }

    public async Task<SupraPaymentPromptDetails> PreparePromptAsync(string storeId, string invoiceId, CancellationToken ct)
    {
        // A pool without free addresses throws PaymentMethodUnavailableException; let BTCPay disable this method for the invoice.
        var address = await pool.AllocateAsync(storeId, invoiceId, ct);
        return new SupraPaymentPromptDetails(address.Address, address.StartBlockHeight ?? 0);
    }

    public object ParsePaymentMethodConfig(JToken config) => (JObject)config;

    public object ParsePaymentPromptDetails(JToken details)
        => details.ToObject<SupraPaymentPromptDetails>(Serializer)
           ?? throw new FormatException($"Invalid {nameof(SupraPaymentMethodHandler)} prompt details");

    public object ParsePaymentDetails(JToken details)
        => details.ToObject<SupraPaymentData>(Serializer)
           ?? throw new FormatException($"Invalid {nameof(SupraPaymentMethodHandler)} payment details");
}
