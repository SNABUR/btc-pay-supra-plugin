using System.Threading;
using System.Threading.Tasks;
using BTCPayServer.Payments;
using BTCPayServer.Plugins.Supra.Data;
using Microsoft.Extensions.Logging;

namespace BTCPayServer.Plugins.Supra.Services;

public class SupraAddressPool(ISupraAddressStore store, SupraRpcClient rpc, ILogger<SupraAddressPool> logger)
{
    private const int MaxAttempts = 3;

    public async Task<SupraAddress> AllocateAsync(string storeId, string invoiceId, CancellationToken ct)
    {
        // ConfigurePrompt can run again for an existing invoice; reuse its address instead of burning another.
        var existing = await store.FindByInvoiceAsync(storeId, invoiceId, ct);
        if (existing is not null)
            return existing;

        var height = await rpc.GetBlockHeightAsync(ct);
        if (height == 0)
        {
            // An unknown floor would let an old deposit look new on a fresh invoice.
            logger.LogWarning("Supra: could not read block height, refusing to allocate an address");
            throw new PaymentMethodUnavailableException("Supra: no se pudo leer la altura de bloque");
        }

        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var address = await store.TryAllocateAsync(storeId, invoiceId, height, ct);
            if (address is not null)
                return address;
        }

        // A concurrent first-time allocation for this invoice won the race; its row is ours now.
        if (await store.FindByInvoiceAsync(storeId, invoiceId, ct) is { } winner)
            return winner;

        throw new PaymentMethodUnavailableException("Supra: no quedan direcciones en el pool");
    }
}
