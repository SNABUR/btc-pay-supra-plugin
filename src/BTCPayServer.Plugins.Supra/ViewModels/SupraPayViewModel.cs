namespace BTCPayServer.Plugins.Supra.ViewModels;

public class SupraPayViewModel
{
    public string StoreName { get; set; } = "";
    public string InvoiceId { get; set; } = "";
    public string Address { get; set; } = "";
    /// <summary>Amount due in SUPRA, formatted for display.</summary>
    public string Amount { get; set; } = "";
    /// <summary>Amount due in SUPRA base units, for StarKey's sendTransaction.</summary>
    public string AmountBaseUnits { get; set; } = "";
    public string Fiat { get; set; } = "";
    /// <summary>StarKey chain id: 8 mainnet, 6 testnet.</summary>
    public string ChainId { get; set; } = "8";
    /// <summary>Absolute URL of this page, for the StarKey mobile deep link.</summary>
    public string PageUrl { get; set; } = "";
    public string InvoiceUrl { get; set; } = "";
    /// <summary>payable, settled or expired.</summary>
    public string State { get; set; } = "payable";
}
