namespace BTCPayServer.Plugins.Supra.Services;

public record SupraRpcOptions(string RpcUrl, string OracleModule);

public record SupraDeposit(string TxHash, long BlockHeight, decimal Amount, int EventIndex);
