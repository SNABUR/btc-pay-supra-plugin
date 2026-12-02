using System.Collections.Generic;
using System.Linq;
using BTCPayServer.Payments;
using BTCPayServer.Payments.Bitcoin;
using BTCPayServer.Plugins.Supra.Services;
using BTCPayServer.Services.Invoices;

namespace BTCPayServer.Plugins.Supra.Payments;

public class SpikeCheckoutModelExtension : ICheckoutModelExtension
{
    private readonly SpikeNetwork _network;
    private readonly IPaymentLinkExtension _paymentLinkExtension;

    public SpikeCheckoutModelExtension(
        PaymentMethodId paymentMethodId,
        IEnumerable<IPaymentLinkExtension> paymentLinkExtensions,
        SpikeNetwork network)
    {
        PaymentMethodId = paymentMethodId;
        _network = network;
        _paymentLinkExtension = paymentLinkExtensions.Single(p => p.PaymentMethodId == PaymentMethodId);
    }

    public PaymentMethodId PaymentMethodId { get; }
    public string Image => _network.CryptoImagePath;
    public string Badge => "";

    public void ModifyCheckoutModel(CheckoutModelContext context)
    {
        context.Model.CheckoutBodyComponentName = BitcoinCheckoutModelExtension.CheckoutBodyComponentName;

        // Same shape as SUPRA: the QR is the bare address. StarKey needs a serialized raw
        // transaction to move SPIKE, so there is no "pay in wallet" deep link for this method.
        context.Model.InvoiceBitcoinUrl = context.Model.InvoiceBitcoinUrlQR =
            _paymentLinkExtension.GetPaymentLink(context.Prompt, context.UrlHelper) ?? "";
        context.Model.ShowPayInWalletButton = false;

        var payment = context.InvoiceEntity.GetPayments(true)
            .Where(p => p.PaymentMethodId == PaymentMethodId)
            .MaxBy(p => p.ReceivedTime);
        if (payment is not null && payment.GetDetails<SupraPaymentData>(context.Handler) is { } data)
        {
            context.Model.ReceivedConfirmations = data.Confirmations;
            context.Model.RequiredConfirmations = SupraConfirmationPolicy.RequiredConfirmations(
                context.InvoiceEntity.SpeedPolicy, data.MinConfirmations > 0 ? data.MinConfirmations : 1);
        }
    }
}
