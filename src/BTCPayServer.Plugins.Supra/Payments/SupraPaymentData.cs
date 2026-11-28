namespace BTCPayServer.Plugins.Supra.Payments;

public record SupraPaymentData(string TxHash, long BlockHeight, int Confirmations, int MinConfirmations);
