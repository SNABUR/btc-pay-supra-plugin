#nullable enable
using BTCPayServer.Payments;
using BTCPayServer.Services.Invoices;
using Microsoft.AspNetCore.Mvc;

namespace BTCPayServer.Plugins.Supra.Payments;

public class SpikePaymentLinkExtension(PaymentMethodId paymentMethodId, SpikeNetwork network) : IPaymentLinkExtension
{
    private readonly SpikeNetwork _network = network;
    public PaymentMethodId PaymentMethodId { get; } = paymentMethodId;

    // SPIKE has no payment URI scheme: the QR is the bare address and the customer sends by hand.
    public string? GetPaymentLink(PaymentPrompt prompt, IUrlHelper? urlHelper) => prompt.Destination;
}
