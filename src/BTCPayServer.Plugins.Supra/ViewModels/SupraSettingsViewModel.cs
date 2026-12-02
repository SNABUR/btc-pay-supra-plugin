#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using BTCPayServer.Plugins.Supra.Data;

namespace BTCPayServer.Plugins.Supra.ViewModels;

public class SupraSettingsViewModel
{
    [Display(Name = "Enable SUPRA payments")]
    public bool Enabled { get; set; }

    [Display(Name = "Minimum confirmations")]
    [Range(1, int.MaxValue, ErrorMessage = "Minimum confirmations must be at least 1.")]
    public int MinConfirmations { get; set; } = 1;

    [Display(Name = "Enable SPIKE payments")]
    public bool SpikeEnabled { get; set; }

    /// <summary>Read-only: the cap is a server setting (BTCPAY_SPIKE_MAX_INVOICE_USD).</summary>
    public decimal SpikeMaxInvoiceUsd { get; set; }

    [Display(Name = "Import SUPRA addresses")]
    public string? Addresses { get; set; }

    public int FreeAddresses { get; set; }
    public int UsedAddresses { get; set; }
    public IReadOnlyList<SupraAddress> RecentAddresses { get; set; } = Array.Empty<SupraAddress>();

    public int TotalAddresses => FreeAddresses + UsedAddresses;

    // Below 20% of the pool left to hand out, or nothing imported yet.
    public bool LowPoolWarning => TotalAddresses == 0 || FreeAddresses * 5 < TotalAddresses;
}
