#nullable enable

using System;

namespace BTCPayServer.Plugins.Supra.Data;

public class SupraAddress
{
    public long Id { get; set; }
    public string StoreId { get; set; } = "";
    public string Address { get; set; } = "";
    public string? InvoiceId { get; set; }
    public long? StartBlockHeight { get; set; }
    public DateTimeOffset AllocatedAt { get; set; }
}
