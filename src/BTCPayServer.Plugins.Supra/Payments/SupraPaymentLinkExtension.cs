#nullable enable
using BTCPayServer.Payments;
using BTCPayServer.Services.Invoices;
using Microsoft.AspNetCore.Mvc;

namespace BTCPayServer.Plugins.Supra.Payments;

public class SupraPaymentLinkExtension(PaymentMethodId paymentMethodId, SupraNetwork network) : IPaymentLinkExtension
{
    private readonly SupraNetwork _network = network;
    public PaymentMethodId PaymentMethodId { get; } = paymentMethodId;

    // SUPRA has no payment URI scheme: the QR is the bare address, BTCPay shows the amount separately.
    public string? GetPaymentLink(PaymentPrompt prompt, IUrlHelper? urlHelper) => prompt.Destination;
}
