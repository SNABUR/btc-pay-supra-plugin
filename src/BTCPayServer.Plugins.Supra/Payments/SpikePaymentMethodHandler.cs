using System;
using System.Threading;
using System.Threading.Tasks;
using BTCPayServer.Data;
using BTCPayServer.Payments;
using BTCPayServer.Plugins.Supra.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BTCPayServer.Plugins.Supra.Payments;

public class SpikePaymentMethodHandler(SpikeNetwork network, SupraAddressPool pool, SpikeOptions options)
    : IPaymentMethodHandler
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
        var invoice = context.InvoiceEntity;

        // The cap is what keeps a single order from swallowing the pool. Above it the method
        // simply is not offered for the invoice.
        if (!string.Equals(invoice.Currency, "USD", StringComparison.OrdinalIgnoreCase))
            throw new PaymentMethodUnavailableException("Spike: the invoice currency must be USD");
        if (invoice.Price > options.MaxInvoiceUsd)
            throw new PaymentMethodUnavailableException(
                $"Spike: {invoice.Price} {invoice.Currency} is above the {options.MaxInvoiceUsd} USD cap");

        var address = await pool.AllocateAsync(context.Store.Id, invoice.Id, CancellationToken.None);
        context.Prompt.Currency = network.CryptoCode;
        context.Prompt.Divisibility = network.Divisibility;
        context.Prompt.Destination = address.Address;
        context.Prompt.Details = JObject.FromObject(
            new SupraPaymentPromptDetails(address.Address, address.StartBlockHeight ?? 0), Serializer);
        context.TrackedDestinations.Add(address.Address);
    }

    public object ParsePaymentMethodConfig(JToken config) => (JObject)config;

    public object ParsePaymentPromptDetails(JToken details)
        => details.ToObject<SupraPaymentPromptDetails>(Serializer)
           ?? throw new FormatException($"Invalid {nameof(SpikePaymentMethodHandler)} prompt details");

    public object ParsePaymentDetails(JToken details)
        => details.ToObject<SupraPaymentData>(Serializer)
           ?? throw new FormatException($"Invalid {nameof(SpikePaymentMethodHandler)} payment details");
}
