#nullable enable

using System.Globalization;
using System.Threading.Tasks;
using BTCPayServer.Client.Models;
using BTCPayServer.Payments;
using BTCPayServer.Plugins.Supra.Services;
using BTCPayServer.Plugins.Supra.ViewModels;
using BTCPayServer.Services.Invoices;
using BTCPayServer.Services.Stores;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NBXplorer;
using NBitcoin;

namespace BTCPayServer.Plugins.Supra.Controllers;

/// <summary>
/// Standalone "pay with StarKey" page. The checkout's native "Pay in wallet" button links here
/// because SUPRA has no payment URI scheme to put in the QR.
/// </summary>
[AllowAnonymous]
[Route("supra/pay/{invoiceId}")]
public class SupraPayController(
    InvoiceRepository invoiceRepository,
    StoreRepository storeRepository,
    NBXplorerNetworkProvider networkProvider) : Controller
{
    private static readonly PaymentMethodId Pmi = PaymentTypes.CHAIN.GetPaymentMethodId("SUPRA");

    [HttpGet("")]
    public async Task<IActionResult> Pay(string invoiceId)
    {
        var invoice = await invoiceRepository.GetInvoice(invoiceId);
        var prompt = invoice?.GetPaymentPrompt(Pmi);
        if (invoice is null || prompt?.Destination is null)
            return NotFound();

        var due = prompt.Calculate().Due;
        var store = await storeRepository.FindStore(invoice.StoreId);
        return View("/Views/Supra/Pay.cshtml", new SupraPayViewModel
        {
            StoreName = store?.StoreName ?? "Spikey Shop",
            InvoiceId = invoice.Id,
            Address = prompt.Destination,
            Amount = due.ToString("0.########", CultureInfo.InvariantCulture),
            AmountBaseUnits = SupraAmounts.ToBaseUnits(due),
            Fiat = invoice.Price.ToString("0.##", CultureInfo.InvariantCulture) + " " + invoice.Currency,
            ChainId = networkProvider.NetworkType == ChainName.Mainnet ? "8" : "6",
            PageUrl = Url.Action("Pay", "SupraPay", new { invoiceId }, Request.Scheme)!,
            InvoiceUrl = Url.Action("Checkout", "UIInvoice", new { invoiceId }) ?? $"/i/{invoiceId}",
            State = invoice.Status == InvoiceStatus.Settled ? "settled"
                : invoice.IsExpired() ? "expired"
                : "payable"
        });
    }
}
