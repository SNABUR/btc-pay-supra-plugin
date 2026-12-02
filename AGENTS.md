# AGENTS.md — BTCPay SUPRA plugin

A BTCPay Server plugin that adds **SUPRA** (the Supra L1 native coin) as a payment method, plus a
StarKey "pay in wallet" page. Live on the merchant's BTCPay (`pay.spikey.shop`), plugin **1.0.10**,
BTCPay **2.4.7**, .NET **10**, `submodules/btcpayserver` pinned.

Read this before changing anything.

## Hard rules

- **Never put a seed or private key on the server.** The plugin only stores public addresses; the
  merchant derives them from his own seed on his machine.
- **One address per invoice, never reused.** `SupraAddressPool` allocates and marks the address used.
  Do not add a path that hands out a used address.
- **No secrets in this repo.** `docs/integration-handoff.md` is gitignored on purpose.
- **Keep `Plugin.cs` `Version` and `<Version>` in the csproj equal, and bump both** (1.0.x) for every
  deploy: BTCPay refuses to replace a plugin with the same version.
- Do not bump the BTCPay submodule casually: the checkout views and the custom CSS target 2.4.7.
- Tests must pass: `dotnet test tests/BTCPayServer.Plugins.Supra.Tests/BTCPayServer.Plugins.Supra.Tests.csproj -c Release`.

## Pieces

| File | Role |
| --- | --- |
| `Plugin.cs` | DI: network, handler, link extension, checkout extension, poller, rate provider, DB context, icon routes |
| `SupraNetwork.cs` | Currency: `SUPRA`, 8 decimals, default rate rules (`SUPRA_BTC` from the Supra oracle) |
| `Payments/SupraPaymentMethodHandler.cs` | Creates the prompt: allocates the address and stores `startBlockHeight` |
| `Payments/SupraPaymentLinkExtension.cs` | The "payment link" is the bare address (SUPRA has no URI scheme) |
| `Payments/SupraCheckoutModelExtension.cs` | Reuses BTCPay's Bitcoin-like checkout body; QR = address, "Pay in wallet" → the StarKey page |
| `Services/SupraAddressPool.cs` + `EfSupraAddressStore.cs` | Address pool per store, in the plugin's own DB |
| `Services/SupraPaymentPoller.cs` | Background scanner: deposits, confirmations, late payments |
| `Services/SupraDepositMatcher.cs` | Matches a deposit to an invoice; strict mode never guesses |
| `Services/SupraConfirmationPolicy.cs` | Confirmations from the store speed policy |
| `Services/SupraOracleRateProvider.cs` | `IRateProvider`: SUPRA/BTC from Supra's oracle module |
| `Controllers/SupraPayController.cs` + `Views/Supra/Pay.cshtml` | Public StarKey page (`/supra/pay/{invoiceId}`) |
| `Services/SupraAmounts.cs` | Decimal → base units (8 decimals) for StarKey's `sendTransaction` |
| `Resources/supra.svg` | Icon (`?v=N` in `CryptoImagePath` busts the checkout cache) |

## How an invoice is paid

1. BTCPay creates the invoice → `ConfigurePrompt` → `pool.AllocateAsync(storeId, invoiceId)` → address +
   `startBlockHeight` in the prompt details.
2. `SupraPaymentPoller` asks the Supra RPC for the address's recent coin transactions, `SupraDepositMatcher`
   matches the amount, `SupraConfirmationPolicy` decides confirmations, the payment is recorded.
3. Late payments are watched for 7 days. When the block height is unknown, strict mode does not invent
   confirmations.

## Checkout

- The QR encodes the **bare address**: SUPRA has no `bitcoin:`-style URI, so nothing prefills the amount.
- "Pay in wallet" (BTCPay's native button) opens `/supra/pay/{invoiceId}`.
- That page talks to StarKey. Important details:
  - `window.starkey.supra` is injected **asynchronously** after load: poll for it, one check is not enough.
  - `connect()` resolves `null` (not a rejection) when the user cancels.
  - `sendTransaction({ from, to, value, chainId: '8' })` takes **base units** (8 decimals), not coins.
  - Mobile: `https://starkey.app/dApps?url=<encoded>` opens the page inside StarKey's in-app browser.
  - The page's QR is that deep link, so a desktop user can continue on the phone. The checkout QR stays
    the address on purpose.
  - Only the invoice's own amount/address are read; nothing is trusted from the URL.

## Adding a second token (e.g. SPIKE)

**Preferred: a second payment method in this repo, not a new plugin.** It shares the chain, the RPC
client, the poller, the address pool and the store settings. A separate plugin would duplicate ~80% of
this code and scan the same chain twice.

Steps, in order:

1. **Currency/network** (`SupraNetwork`-like): `CryptoCode`, `DisplayName`, the token's real
   `Divisibility`, icon.
2. **Handler**: `ConfigurePrompt` allocates an address (own pool or the same pool, but keep the
   accounting separate) and stores the **coin type** in the prompt details.
3. **Listener**: native SUPRA is matched by amount alone today. A second token **must** filter deposits
   by coin type (Move `CoinType` / `FungibleStore`), or one token's transfer will be credited to the other.
4. **Rate provider** (mandatory — every crypto prompt needs a rate): `IRateProvider` + a rate rule such
   as `SPIKE_USD = spikeamm(SPIKE_USD)`. With no market feed, the AMM is the price source:
   - spot is manipulable, do not use it raw;
   - use a TWAP or a sampled average held by the plugin;
   - add a 3–5% buffer, a per-invoice cap relative to pool depth, and a short expiry;
   - keep a kill switch (disable the method) that needs no deploy.
5. **Branding**: name and icon in the checkout; `?v=N` on the image path after changing the asset.
6. **Tests**: base-unit conversion, coin-type filtering, rate edge cases (zero/absent/stale price).

Open questions to answer before writing code: is the token a Supra **Move** coin or a **SupraEVM**
ERC-20 (different listener), how many **decimals**, pool **TVL**, and whether the AMM exposes a **TWAP**.

### SPIKE (verified on-chain, 2026-12-02)

- Fungible-asset metadata `0xf199782bff16646c43de02fe1ca4244def5ea7abe0796a4f45002795e6f6ca35`
  ("Supra Spike", symbol `SPIKE`, **3 decimals**), with a **paired legacy coin**
  `0xfec116479f1fd3cb9732cc768e6061b0e45b178a610b9bc23c2143a6493e794::memecoins::SPIKE`.
  Hoglet's pools wrap the coin in its own wrapper object
  (`0xbcfcfd6c0be81514c01d2b95c4148dfa9849c03f5ffca87c5baa456eb13da975`), not the FA metadata.
- Price source (Move view, no JS SDK):
  `0x3045d27b5fada1e30897a741fb184e48ef0bff3717aea23918ebc1e5c7153083::price_aggregator::get_coin_price_in_usd(coinType)`
  → `["19049698","18"]` = `raw / 10^18` = **~$1.9e-11 per SPIKE**, which matches both Hoglet pools.
  `get_token_price_in_usd` returns 0 for the FA metadata; pass the wrapper address or use the coin variant.
- **Liquidity is the blocker**: the Hoglet pools are ~$90-130 TVL. A $1 order is ~2.5% impact plus
  fees; $5 is 10%+; $60 would be ~70% of the pool. The Hoglet dev's guidance: cap SPIKE invoices at
  **$1-2** (or ~$5 with a live spot/liquidity check), 2-5% buffer and a 10-15 min expiry. Larger
  amounts need off-chain routing across Atmos + Dexlyn + Hoglet.
- Price freshness: `amm_oracle_v2` TWAP window is 15-45+ min (CYCLE 1800s, MIN_WINDOW 900s), and the
  Supra Oracle SUPRA/USD feed rejects prices older than 1800s.
- Deposits arrive through **either** path, so the listener must watch both:
  `0x1::coin::DepositEvent` for the CoinType and `0x1::fungible_asset::Deposit` for metadata
  `0xf19978...`.
- At this price $1 is ~52.5 **billion** SPIKE: quote whole SPIKE (divisibility 0). Base units are
  3 decimals, not 8 - a shared `ToBaseUnits` needs the divisibility as a parameter.

#### Implemented (dormant), 1.0.14

- `SpikeNetwork` (`SPIKE`, divisibility 0, icon `Resources/spike.png`), `SpikePaymentMethodHandler`
  (enforces the cap), `SpikeCheckoutModelExtension` (address QR, no wallet deep link),
  `SpikeRateProvider` (`SPIKE_BTC` from the aggregator, 3% buffer), and the **same**
  `SupraPaymentPoller` registered a second time with `SupraAsset.Spike` (shared address pool, one
  address per invoice).
- **Off by default**: the store has no `SPIKE-CHAIN` payment method config until the toggle in
  Store -> SUPRA settings -> "Enable SPIKE payments" is saved. The settings page also shows the cap.
- Cap: server setting `BTCPAY_SPIKE_MAX_INVOICE_USD` (default `2`); above it `ConfigurePrompt` throws
  `PaymentMethodUnavailableException`, so the method is not offered for that invoice. Raise it as the
  pool grows, then restart BTCPay.
- Listener: parses `0x1::coin::CoinDeposit` for the SPIKE coin type, which is the path the AMM and
  wallets use today. **FA transfers (`0x1::fungible_asset::Deposit`) are not parsed yet**: confirm
  with a real 1 SPIKE payment before enabling, and add the FA branch if the wallet used that path.



## SUPRA quoting

`SupraNetwork.Divisibility = 0`: invoices ask for whole SUPRA (BTCPay rounds dues **up**), while the
chain keeps 8 decimals and payments are parsed in base units (`SupraAmounts`). Only SUPRA does this;
the stablecoins keep their own divisibility. Existing invoices keep the divisibility stored in their
prompt.

## Address pools (do not run out)

- **One address per invoice.** SUPRA/SPIKE share `SupraPlugin.Addresses`; the EVM methods use the
  third-party USDC/USDt pools. `TryAllocateAsync` never hands out an address that has an invoice.
- **Recycling (SUPRA/SPIKE)**: `SupraPaymentPoller` (the SUPRA instance only) frees an address
  **7 days after its invoice ended** (Settled/Expired/Invalid; never New/Processing), whether it
  received a payment or not - the same model as the Tether plugin, with a 7-day safety window instead
  of releasing on settlement. Late payments inside the window still go to the original invoice; after
  it the address can be reused, so sweep the funds if you want them apart. Runs at most 25 per tick.
- The pool is therefore **invoices in the last 7 days**, not lifetime sales: 1100 addresses is
  ~157 invoices/day. You only need to import more if that concurrency is exceeded.
- Top up (seed stays on the merchant's machine):

  ```bash
  cd tools
  MNEMONIC="$(read -rsp 'Seed: ' m; echo "$m"; unset m)" \
    node generate-addresses.ts --start 100 --count 1000 > /tmp/supra-more.txt
  ```

  then paste the file in Store -> SUPRA -> "Import addresses". Duplicates are skipped.
- **EVM pools** (USDC/USDt) are third-party and recycle after the store's **monitoring expiration**
  (24h today): 20 addresses = ~20 orders/day. Size the batch (e.g. 500 per method) for the volume.

## Build, package, deploy

```bash
dotnet build src/BTCPayServer.Plugins.Supra/BTCPayServer.Plugins.Supra.csproj -c Release
dotnet run --project submodules/btcpayserver/BTCPayServer.PluginPacker/BTCPayServer.PluginPacker.csproj \
  -- src/BTCPayServer.Plugins.Supra/bin/Release/net10.0 BTCPayServer.Plugins.Supra ./plugin-artifacts
```

Upload the `.btcpay` in **Server → Plugins → Upload**, then **Restart now**; the restart takes 40–90 s.
On the live server the plugin runs from a Docker volume — never edit it by hand.

## State and known limits

- Only **SUPRA** has been paid end-to-end with real money. The EVM methods (USDC/USDT) come from the
  third-party USDt plugin and are untested with real funds.
- **USDT-BSC disabled**: the token has 18 decimals and the checkout showed `59.990000000000000000`.
- **TRON disabled**: free TronGrid cannot sustain the block scan (429s, stalled listener).
- The StarKey flow has not been signed by a real wallet yet.
- The QR is not a payment URI: scanning it yields the address, nothing more.
- `graphify-out/graph.json` is a knowledge graph of this repo (gitignored). Query it with
  `graphify query "<question>"` before grepping around.
