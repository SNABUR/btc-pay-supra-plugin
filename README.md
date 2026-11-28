# Supra Payments for BTCPay Server

A [BTCPay Server](https://btcpayserver.org) plugin that lets a store accept **SUPRA**, the native
coin of [Supra](https://supra.com) L1, as a payment method.

The plugin quotes invoice amounts from the Supra oracle, assigns one address from a pre-generated
pool to each invoice, watches that address through a Supra RPC node, and settles the invoice when
the payment reaches the required number of confirmations.

## Requirements

- BTCPay Server **2.4.7 or later**
- PostgreSQL (already required by BTCPay Server)
- Node.js 20.19 or later, only to generate addresses locally
- A Supra RPC endpoint; the public endpoints work for testing but are rate limited

The plugin is **watch-only**. It stores public addresses, never private keys or a seed phrase.

## Installation

### From a packaged build (Plugin Builder or local packer)

1. Build the plugin in Release mode and package it with
   [`BTCPayServer.PluginPacker`](https://github.com/btcpayserver/btcpayserver/tree/master/BTCPayServer.PluginPacker):

   ```bash
   dotnet build src/BTCPayServer.Plugins.Supra/BTCPayServer.Plugins.Supra.csproj -c Release
   dotnet run --project submodules/btcpayserver/BTCPayServer.PluginPacker/BTCPayServer.PluginPacker.csproj -- \
       src/BTCPayServer.Plugins.Supra/bin/Release/net10.0 \
       BTCPayServer.Plugins.Supra \
       ./plugin-artifacts
   ```

   The same flow is available on [Plugin Builder](https://plugin-builder.btcpayserver.org/): point a
   build at this repository and download the resulting `.btcpay` file.

2. In BTCPay Server, sign in as a server administrator, open **Manage Plugins → Upload Plugin**,
   select the `.btcpay` file, upload it, and restart the server when asked.

### Development (`DEBUG_PLUGINS`)

```bash
git clone --recurse-submodules <this-repository>
cd <repository-directory>
./plugin-register.sh
```

`plugin-register.sh` writes the built plugin path to `submodules/btcpayserver/BTCPayServer/appsettings.dev.json`
under `DEBUG_PLUGINS`. Start the BTCPay development dependencies and run BTCPay Server from the
`BTCPayServer: Bitcoin-HTTPS` launch profile; the plugin loads at startup.

```bash
cd submodules/btcpayserver/BTCPayServer.Tests
docker compose up -d dev
```

## Generating the address pool

Generate addresses offline from a BIP-39 mnemonic:

```bash
cd tools
npm install          # or: pnpm install
node generate-addresses.ts --mnemonic "<your 24 words>" --count 100 > addresses.txt
```

The command prints one address per line and nothing else. It never prints private keys. The same
derivation is available through `npx tsx generate-addresses.ts ...`.

Derivation follows the Supra Move standard: SLIP-0010 ed25519 at
`m/44'/637'/{index}'/0'/0'`, with the address computed as
`0x` + `sha3_256(pubkey || 0x00)`. This matches `SupraAccount.fromDerivePath` in `supra-l1-sdk`.
Indexes start at 0 and are used in order.

Keep the mnemonic offline and backed up: the plugin cannot spend from these addresses, so the
mnemonic is the only way to move the funds later. Never commit it or paste it into the BTCPay UI.
The phrase also lands in your shell history: clear that entry afterwards, or prefix the command with
a space when `HISTCONTROL` contains `ignorespace`.

## Loading the pool and enabling payments

1. Open the store in BTCPay Server and choose **SUPRA** in the store navigation.
2. Paste the generated addresses into **Import addresses**, one per line, and save. Duplicates are
   skipped; malformed lines reject the whole import. The page shows free and used addresses and
   warns when the pool is running low.
3. Set **MinConfirmations** (default `1`) on the same page.
4. Enable the payment method in **Store → Payment Methods → Supra**. BTCPay's own payment-method
   page is what makes SUPRA available at checkout; the plugin page only manages the pool and the
   confirmation setting.

If the pool has no free address, the payment method is unavailable for new invoices. Import more
addresses before the pool runs out. Every invoice consumes one address permanently, even if it is
never paid, so generate a comfortable surplus.

The `Enabled` toggle on the plugin page is stored but not read by the payment handler; enabling
the method in **Payment Methods** is what controls checkout availability.

## RPC endpoint and networks

The server reads the Supra RPC URL from the `BTCPAY_SUPRA_RPC_URL` environment variable (or the
equivalent BTCPay configuration key). When unset, it defaults to:

| BTCPay network | Default RPC URL |
| --- | --- |
| mainnet | `https://rpc-mainnet.supra.com` |
| testnet | `https://rpc-testnet.supra.com` |

The network is selected by BTCPay itself (`BTCPAY_NETWORK=mainnet` or `testnet`); explorer links
follow the same setting. Use your own Supra node in production if you can: the public RPC rate
limits requests, and the poller backs off up to 5 minutes when it receives HTTP 429.

Because the RPC is queried by address, the RPC operator can see which addresses your store is
watching. That is a privacy trade-off of using a third-party endpoint.

## How settlement works

The poller runs every 30 seconds and looks at invoices that are still monitored by BTCPay. For each
SUPRA invoice it reads the deposit events of the assigned address, records new deposits, and updates
their confirmation count.

An invoice's payment settles at the higher of the store's **MinConfirmations** and the requirement
implied by BTCPay's invoice **SpeedPolicy**:

| SpeedPolicy | Confirmations |
| --- | --- |
| HighSpeed | 0 |
| MediumSpeed | 1 |
| LowMediumSpeed | 2 |
| LowSpeed | 6 |

With the default `MinConfirmations = 1`, a HighSpeed invoice still needs one confirmation. Set
`MinConfirmations` higher for stronger finality guarantees; Supra blocks are fast, so the practical
wait is usually short.

Only successful `CoinDeposit` events of `0x1::supra_coin::SupraCoin` count. Token transfers,
failed transactions, and zero-value deposits are ignored. If Supra enables the fungible-asset
migration flags, the plugin stops deposit detection rather than credit the wrong asset.

## Limitations

- **No sweep or withdrawal.** The plugin never holds keys and cannot move funds. Import the mnemonic
  into a Supra wallet to spend the balance accumulated at pool addresses.
- **One address per invoice.** Addresses are burned on allocation and are not recycled, which keeps
  payment attribution simple but requires a large enough pool.
- **Native SUPRA only.** Only the native coin's `CoinStore` deposits are detected; other fungible
  assets and NFTs are not supported.
- **Seven-day invoice window.** Invoices older than seven days are no longer polled.
- **No payment URI.** Supra has no registered payment URI scheme, so the checkout QR code encodes
  the bare address and BTCPay displays the amount separately.
- **No refunds or reorg handling beyond confirmations.** A deposit that disappears in a reorg after
  it was settled is not reversed automatically.
- **Public RPC visibility.** See the privacy note above.

## Development

Requirements: .NET SDK 10, Git with submodule support, and Docker for the BTCPay development
dependencies.

```bash
dotnet build
dotnet test tests/BTCPayServer.Plugins.Supra.Tests
```

The address tool has a self-check with a fixed mnemonic and the address produced by
`supra-l1-sdk`:

```bash
cd tools && npx tsx generate-addresses.ts --selftest   # prints OK
```

### Migrations

The template excludes BTCPay runtime assemblies from the plugin output. `dotnet ef` cannot load
`SupraDbContext` without them, so opt in to copying those assemblies for the design-time command
(install `dotnet-ef` 10.0.14 to match the EF Core Design package first):

```bash
export EF_DESIGN_TIME=true
dotnet ef migrations add <Name> \
    --project src/BTCPayServer.Plugins.Supra \
    --context SupraDbContext \
    --output-dir Data/Migrations
```

Leave `EF_DESIGN_TIME` unset for normal builds; the switch only affects the invocation that runs
`dotnet ef`. Migrations are applied automatically by `AddPluginDbContext` when BTCPay Server starts.

### Plugin metadata

BTCPay reads a plugin's identity from the compiled assembly: `Product`, `Description`, and
`Version` in `BTCPayServer.Plugins.Supra.csproj`, `Version` and the BTCPay dependency in `Plugin.cs`,
and the assembly name as the plugin ID. There is no source-level JSON manifest to maintain;
`BTCPayServer.PluginPacker` generates the `.btcpay.json` manifest when packaging.

## License

MIT. See [LICENSE](LICENSE).
