using System;
using System.Globalization;
using System.Net.Http;
using BTCPayServer.Abstractions.Contracts;
using BTCPayServer.Abstractions.Models;
using BTCPayServer.Configuration;
using BTCPayServer.Hosting;
using BTCPayServer.Payments;
using BTCPayServer.Plugins.Supra.Data;
using BTCPayServer.Plugins.Supra.Payments;
using BTCPayServer.Plugins.Supra.Services;
using BTCPayServer.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NBitcoin;
using NBXplorer;

namespace BTCPayServer.Plugins.Supra;

public class Plugin : BaseBTCPayServerPlugin
{
    public override System.Version Version => new(1, 0, 16);

    public override IBTCPayServerPlugin.PluginDependency[] Dependencies { get; } =
    {
        new IBTCPayServerPlugin.PluginDependency { Identifier = nameof(BTCPayServer), Condition = ">=2.4.7" }
    };

    public override void Execute(IServiceCollection services)
    {
        var chainName = ((PluginServiceCollection)services).BootstrapServices
            .GetRequiredService<NBXplorerNetworkProvider>().NetworkType;
        var configuration = ((PluginServiceCollection)services).BootstrapServices
            .GetRequiredService<IConfiguration>();

        var rpcUrl = configuration.GetOrDefault<string>("BTCPAY_SUPRA_RPC_URL", null)
                     ?? (chainName == ChainName.Mainnet
                         ? "https://rpc-mainnet.supra.com"
                         : "https://rpc-testnet.supra.com");
        var oracleModule = chainName == ChainName.Mainnet
            ? "0xe3948c9e3a24c51c4006ef2acc44606055117d021158f320062df099c4a94150::supra_oracle_storage"
            : "0x5615001f63d3223f194498787647bb6f8d37b8d1e6773c00dcdd894079e56190::supra_oracle_storage";
        services.AddSingleton(new SupraRpcOptions(rpcUrl, oracleModule));

        // Spike is dormant until the store enables it; the cap keeps a single order from
        // swallowing the token's tiny pool. Raise it with BTCPAY_SPIKE_MAX_INVOICE_USD.
        var spikeMaxUsd = decimal.TryParse(
            configuration.GetOrDefault<string>("BTCPAY_SPIKE_MAX_INVOICE_USD", null),
            NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedSpikeMax) && parsedSpikeMax > 0
            ? parsedSpikeMax
            : 2m;
        services.AddSingleton(new SpikeOptions(spikeMaxUsd));
        services.AddHttpClient("supra", c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddSingleton(sp => new SupraRpcClient(
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<SupraRpcOptions>(),
            sp.GetRequiredService<ILogger<SupraRpcClient>>()));

        services.AddRateProvider<SupraOracleRateProvider>();
        services.AddRateProvider<SpikeRateProvider>();

        services.AddPluginDbContext<SupraDbContext>();
        services.AddSingleton<ISupraAddressStore, EfSupraAddressStore>();
        services.AddSingleton<SupraAddressPool>();
        services.AddUIExtension("store-nav", "/Views/Supra/StoreNavSupraExtension.cshtml");

        var network = new SupraNetwork();
        var pmi = PaymentTypes.CHAIN.GetPaymentMethodId(network.CryptoCode);
        services.AddDefaultPrettyName(pmi, network.DisplayName);
        services.AddSingleton(provider =>
            (IPaymentMethodHandler)ActivatorUtilities.CreateInstance(
                provider, typeof(SupraPaymentMethodHandler), network));
        services.AddSingleton(provider =>
            (IPaymentLinkExtension)ActivatorUtilities.CreateInstance(
                provider, typeof(SupraPaymentLinkExtension), network, pmi));
        services.AddSingleton(provider =>
            (ICheckoutModelExtension)ActivatorUtilities.CreateInstance(
                provider, typeof(SupraCheckoutModelExtension), network, pmi));
        services.AddHostedService(provider =>
            ActivatorUtilities.CreateInstance<SupraPaymentPoller>(provider, pmi, SupraAsset.Supra));
        services.AddBTCPayNetwork(network)
            .AddTransactionLinkProvider(pmi, new DefaultTransactionLinkProvider(
                chainName == ChainName.Mainnet
                    ? "https://suprascan.io/txn/{0}"
                    : "https://testnet.suprascan.io/txn/{0}"));

        // Spike: same chain, same address pool, same poller, different coin and rate source.
        var spikeNetwork = new SpikeNetwork();
        var spikePmi = PaymentTypes.CHAIN.GetPaymentMethodId(spikeNetwork.CryptoCode);
        services.AddDefaultPrettyName(spikePmi, spikeNetwork.DisplayName);
        services.AddSingleton(provider =>
            (IPaymentMethodHandler)ActivatorUtilities.CreateInstance(
                provider, typeof(SpikePaymentMethodHandler), spikeNetwork));
        services.AddSingleton(provider =>
            (IPaymentLinkExtension)ActivatorUtilities.CreateInstance(
                provider, typeof(SpikePaymentLinkExtension), spikeNetwork, spikePmi));
        services.AddSingleton(provider =>
            (ICheckoutModelExtension)ActivatorUtilities.CreateInstance(
                provider, typeof(SpikeCheckoutModelExtension), spikeNetwork, spikePmi));
        services.AddHostedService(provider =>
            ActivatorUtilities.CreateInstance<SupraPaymentPoller>(provider, spikePmi, SupraAsset.Spike));
        services.AddBTCPayNetwork(spikeNetwork)
            .AddTransactionLinkProvider(spikePmi, new DefaultTransactionLinkProvider(
                chainName == ChainName.Mainnet
                    ? "https://suprascan.io/txn/{0}"
                    : "https://testnet.suprascan.io/txn/{0}"));
    }
}
