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
        var height = await rpc.GetBlockHeightAsync(ct);
        if (height == 0)
            logger.LogWarning("Supra: could not read block height, watching payments from height 0");

        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var address = await store.TryAllocateAsync(storeId, invoiceId, height, ct);
            if (address is not null)
                return address;
        }

        throw new PaymentMethodUnavailableException("Supra: no quedan direcciones en el pool");
    }
}
