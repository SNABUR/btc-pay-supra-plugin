using BTCPayServer.Abstractions.Contracts;
using BTCPayServer.Abstractions.Models;
using BTCPayServer.Hosting;
using BTCPayServer.Payments;
using BTCPayServer.Services;
using Microsoft.Extensions.DependencyInjection;
using NBitcoin;
using NBXplorer;

namespace BTCPayServer.Plugins.Supra;

public class Plugin : BaseBTCPayServerPlugin
{
    public override System.Version Version => new(1, 0, 0);

    public override IBTCPayServerPlugin.PluginDependency[] Dependencies { get; } =
    {
        new IBTCPayServerPlugin.PluginDependency { Identifier = nameof(BTCPayServer), Condition = ">=2.4.7" }
    };

    public override void Execute(IServiceCollection services)
    {
        var chainName = ((PluginServiceCollection)services).BootstrapServices
            .GetRequiredService<NBXplorerNetworkProvider>().NetworkType;

        var network = new SupraNetwork();
        var pmi = PaymentTypes.CHAIN.GetPaymentMethodId(network.CryptoCode);
        services.AddDefaultPrettyName(pmi, network.DisplayName);
        services.AddBTCPayNetwork(network)
            .AddTransactionLinkProvider(pmi, new DefaultTransactionLinkProvider(
                chainName == ChainName.Mainnet
                    ? "https://suprascan.io/txn/{0}"
                    : "https://testnet.suprascan.io/txn/{0}"));
    }
}
