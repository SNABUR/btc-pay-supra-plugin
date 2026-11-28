using System;

namespace BTCPayServer.Plugins.Supra.Data;

public class SupraStoreSettings
{
    public string StoreId { get; set; } = "";
    public bool Enabled { get; set; }
    public int MinConfirmations { get; set; } = 1;
    public DateTimeOffset UpdatedAt { get; set; }
}
