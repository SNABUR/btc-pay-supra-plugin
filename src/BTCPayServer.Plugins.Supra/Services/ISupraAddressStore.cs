#nullable enable

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BTCPayServer.Plugins.Supra.Data;

namespace BTCPayServer.Plugins.Supra.Services;

public interface ISupraAddressStore
{
    Task<SupraAddress?> FindByInvoiceAsync(string storeId, string invoiceId, CancellationToken ct);
    Task<SupraAddress?> TryAllocateAsync(string storeId, string invoiceId, long startBlockHeight, CancellationToken ct);
    Task<int> CountFreeAsync(string storeId, CancellationToken ct);
    Task<(int Imported, int Skipped)> ImportAsync(string storeId, IReadOnlyList<string> addresses, CancellationToken ct);
}
