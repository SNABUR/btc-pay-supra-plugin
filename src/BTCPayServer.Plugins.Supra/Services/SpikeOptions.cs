namespace BTCPayServer.Plugins.Supra.Services;

/// <summary>
/// Server-level SPIKE limits. The cap exists because SPIKE's market cap is tiny: an invoice
/// bigger than the pool can absorb would leave the merchant with tokens nobody can buy.
/// Set it with BTCPAY_SPIKE_MAX_INVOICE_USD (default 2).
/// </summary>
public record SpikeOptions(decimal MaxInvoiceUsd);
