# Plugin de pagos SUPRA para BTCPay Server — diseño

Fecha: 2026-11-28
Estado: borrador, pendiente de aprobación
Repo: `btc-pay-supra-pluginj` (vacío, sin git todavía)

## 1. Intención y por qué

Un comercio que corre BTCPay Server debe poder aceptar **SUPRA**, la moneda nativa de Supra L1,
como método de pago, cobrando en su moneda de tienda y con la misma experiencia que con BTC:
factura, dirección de pago, QR, detección de depósito y liquidación.

Se publicará como plugin open source instalable desde el Plugin Builder de BTCPay, para que
cualquier comercio o proyecto de Supra lo use sin tocar el core de BTCPay.

## 2. Objetivos

- Método de pago "SUPRA" a nivel de tienda, disponible en instancias mainnet y testnet.
- **Una dirección nueva por factura**, tomada de un pool de direcciones que administra el comercio.
- Precio de la factura vía el oráculo nativo de Supra (par 500, `SUPRA_USDT`) como rate source del plugin.
- Detección de depósitos por polling al RPC público de Supra, con confirmaciones y liquidación
  según el `SpeedPolicy` de la tienda.
- Checkout con monto, dirección y QR.
- Sin custodia de claves y sin nodo propio.

## 3. No-objetivos

- Enviar o barrer fondos (sweep), firmar transacciones, o gestionar semillas.
- Otros fungible assets de Supra (solo SUPRA nativo).
- Refunds, payouts, conversión automática a BTC.
- Lightning ni swap.

Anti-objetivos: guardar cualquier clave privada; modificar BTCPay core; exigir un nodo Supra;
requerir un servicio externo de indexado.

## 4. Restricciones y hechos verificados

Verificado en vivo el 2026-11-28 contra los RPC públicos:

| Hecho | Valor |
|---|---|
| RPC mainnet / testnet | `https://rpc-mainnet.supra.com` / `https://rpc-testnet.supra.com`, keyless |
| Módulo oráculo mainnet | `0xe3948c9e3a24c51c4006ef2acc44606055117d021158f320062df099c4a94150::supra_oracle_storage` |
| Módulo oráculo testnet | `0x5615001f63d3223f194498787647bb6f8d37b8d1e6773c00dcdd894079e56190::supra_oracle_storage` |
| Par SUPRA/USDT | id `500`; `get_price(500)` → `[precio, decimales, ts_ms, ts_ms]` con 18 decimales |
| Par BTC/USDT | id `0`, mismo formato (se usa para derivar SUPRA_BTC) |
| Precio leído | `116700000000000 / 1e18 = 0.0001167 USD/SUPRA` (CoinGecko: 0.00011653) |
| SUPRA nativo | `0x1::supra_coin::SupraCoin`, `decimals: 8` |
| Dirección Supra | `0x` + 64 hex = `SHA3-256(pubkey_ed25519 ‖ 0x00)` |
| Balance | `POST /rpc/v3/view` `0x1::coin::balance<0x1::supra_coin::SupraCoin>` |
| Depósitos | `GET /rpc/v4/accounts/{addr}/coin_transactions` y `fa_transactions` (cursor `x-supra-cursor`) |
| Altura de bloque | `GET /rpc/v3/block` → `header.height` |

Esquema verificado de `coin_transactions` (consulta real a mainnet): devuelve las transacciones
completas, no solo eventos, con `block_header.height`, `output.Move.events` y `payload`. Un
depósito entrante se reconoce por `0x1::coin::CoinDeposit` con `data.account` = dirección de la
factura y `data.coin_type` = `0x1::supra_coin::SupraCoin`; una transferencia puede emitir a la vez
eventos coin y FA, así que el conteo se deduplica por evento económico, no por endpoint.

Plataforma BTCPay: .NET 10, plugin contra `BTCPayServer.Abstractions` y el proyecto BTCPayServer
como submódulo git (plantilla oficial `btcpayserver-plugin-template`). Dependencia declarada:
`BTCPayServer >= 2.3.7` (misma base que el plugin de Monero, usado como referencia).

BTCPay 2.3.3 retiró CoinGecko como rate source, así que el precio de SUPRA **debe** venir del
plugin; no se asume que exista un proveedor externo que lo cubra.

## 5. Enfoques considerados

**A. Dirección fija por tienda.** Simple, cero claves. Rechazado: dos facturas del mismo monto
en la misma ventana se confunden; no es aceptable para un plugin público.

**B. Derivar direcciones de una semilla en el plugin.** Es lo que hace una pasarela típica, pero
ed25519 no tiene derivación pública: para generar la dirección de cada factura el plugin necesita
la semilla privada, es decir, una clave con capacidad de gasto dentro de un servicio web.
Rechazado por seguridad; el repo es público y lo instala cualquiera.

**C. Pool de direcciones (elegido).** El comercio genera N direcciones offline con una herramienta
del repo (solo direcciones, la semilla se queda con él), las pega en la configuración de la tienda
y el plugin consume una por factura. Sin claves, sin criptografía de derivación en C#, direcciones
únicas. Coste: recargar el pool, y el plugin avisa cuando quedan pocas.

La dirección **se consume para siempre**: no vuelve al pool aunque la factura expire impaga. Es el
mismo comportamiento que BTCPay con las direcciones BTC (nunca reutiliza) y evita acreditar un pago
tardío a la factura equivocada. El coste es que cada factura impaga gasta una dirección; se mitiga
con el aviso de pool bajo (20 %) y con que el script genera lotes grandes en segundos.

Rate source: `IRateProvider` propio contra el oráculo on-chain. Alternativas (CoinGecko con API key,
Kraken) descartadas: dependencia externa e innecesaria cuando el oráculo de Supra es la fuente
canónica y ya está verificada.

## 6. Arquitectura

Un solo proyecto de plugin, siguiendo la plantilla oficial:

```
src/BTCPayServer.Plugins.Supra/
  BTCPayServer.Plugins.Supra.csproj
  SupraPlugin.cs                  # BaseBTCPayServerPlugin: registra todo
  SupraNetwork.cs                 # BTCPayNetwork: CryptoCode SUPRA, Divisibility 8
  Payments/
    SupraPaymentMethodHandler.cs  # IPaymentMethodHandler
    SupraPaymentPromptDetails.cs  # { AddressId, Address }
    SupraPaymentData.cs           # { TxHash, BlockHeight, Confirmations, Asset }
    SupraPaymentLinkExtension.cs  # IPaymentLinkExtension -> uri de pago
    SupraCheckoutModelExtension.cs# ICheckoutModelExtension, reusa el body del core
  Services/
    SupraRpcClient.cs             # HTTP al RPC (view, coin_transactions, block)
    SupraOracleRateProvider.cs    # IRateProvider -> SUPRA_USD
    SupraAddressPool.cs           # asignación atómica de direcciones
    SupraPaymentPoller.cs         # BackgroundService de detección
  Data/
    SupraDbContext.cs
    SupraStoreSettings.cs
    SupraAddress.cs
  Controllers/SupraStoreController.cs
  Views/Supra/Settings.cshtml
  Resources/supra.svg
tests/BTCPayServer.Plugins.Supra.Tests/
tools/generate-addresses.ts       # genera direcciones (sin claves) desde un mnemónico
submodules/btcpayserver/
```

Registro en `Execute(IServiceCollection)`:

- `AddBTCPayNetwork(SupraNetwork)` (extiende `BTCPayNetworkBase`, como Monero) +
  `AddTransactionLinkProvider(pmi, ...)` (explorer: suprascan.io).
- `AddRateProvider<SupraOracleRateProvider>()`.
- `IPaymentMethodHandler`, `IPaymentLinkExtension` y `ICheckoutModelExtension`; el checkout reusa
  el body estándar (`BitcoinCheckoutModelExtension.CheckoutBodyComponentName`) y muestra dirección
  y QR a partir de `InvoiceBitcoinUrl`, sin vista propia.
- `SupraPaymentPoller` como hosted service, `AddPluginDbContext<SupraDbContext>()`.
- `AddUIExtension` para la página de configuración de la tienda.

`SupraNetwork`:
`CryptoCode = "SUPRA"`, `DisplayName = "Supra"`, `Divisibility = 8`,
`DefaultRateRules = ["SUPRA_X = SUPRA_BTC * BTC_X", "SUPRA_BTC = supraoracle(SUPRA_BTC)"]`
(mismo patrón que LTC/Monero; `BTC_X` ya lo resuelve el rate source BTC de la tienda).

**Red:** una instancia de BTCPay corre una sola red (`ChainName` mainnet o testnet), así que el
plugin se construye para esa red, igual que el plugin de Monero: un `SupraNetwork`, un módulo de
oráculo y un explorer. El RPC se configura a nivel de instancia con `BTCPAY_SUPRA_RPC_URL`
(por defecto el público de la red); no es por tienda, para que el rate provider global y el poller
usen siempre el mismo nodo.

## 7. Flujo

**Configuración (tienda → Supra).** Activar, RPC URL (por defecto según ChainName), pegar pool
(una dirección por línea o CSV), ver direcciones disponibles/usadas, última sincronización.

**Creación de factura.** El handler toma la siguiente dirección libre del pool en una transacción
de BD (índice único por tienda+dirección), setea `Prompt.Currency = "SUPRA"`,
`Prompt.Divisibility = 8`, `Prompt.Destination = address`, `Details = { AddressId, Address }` y
`TrackedDestinations.Add(address)`. Guarda `StartBlockHeight` = altura actual del RPC (cacheada
como máximo 5 s) para ignorar cualquier depósito anterior a la asignación. Si el pool está vacío:
`PaymentMethodUnavailableException` con mensaje claro ("Supra: no quedan direcciones en el pool").

**Precio.** `GetRatesAsync` consulta `get_price(500)` y `get_price(0)` y devuelve
`PairRate("SUPRA_BTC", SUPRA_USD / BTC_USD)`. Rechaza el precio si el timestamp de cualquiera de los
dos es más viejo que 5 minutos o si un valor es <= 0; cachea 60 s. `SUPRA_X` se resuelve con la regla
por defecto, igual que LTC. Ambos pares están vivos en testnet también (verificado, mismo formato y
timestamp fresco).

**Detección.** Cada 30 s, para las facturas con este método creadas en los últimos 7 días (cualquier
estado), se piden las últimas 20 transacciones de la dirección de la factura en `coin_transactions`
(sin cursor; se deduplica por `(txHash, coinType, monto, cuenta)`). Se aceptan solo eventos
`0x1::coin::CoinDeposit` con `coin_type = 0x1::supra_coin::SupraCoin`, `account` = dirección de la
factura y `blockHeight >= StartBlockHeight`. Un `429` del RPC corta el tick y aplica backoff
exponencial (30 s → 5 min) sin perder estado.

SUPRA vive hoy en `CoinStore` en mainnet y testnet (las features 64/65 de migración a FA están
apagadas). El poller lee esas flags al arrancar y, si están encendidas, se detiene con error
explícito en vez de acreditar mal: `shortcut:` depósitos vía FA no soportados hasta la migración. Se aceptan solo depósitos con
`blockHeight >= StartBlockHeight` y evento `CoinDeposit` de `0x1::supra_coin::SupraCoin` o
`fungible_asset::Deposit` del store primario de `0xa` (que representan el mismo SUPRA). Clave de
deduplicación: `(txHash, activo normalizado, monto, dirección destino)`; así un mismo movimiento que
aparezca en ambos endpoints se cuenta una sola vez. Por cada depósito nuevo se crea un `PaymentData`
con `PaymentService.AddPayment`, `Currency = "SUPRA"`, y se publica `ReceivedPayment` /
`InvoiceNeedUpdateEvent`. Confirmaciones = `alturaActual - blockHeight + 1`. Se liquidan cuando
alcanzan el umbral del `SpeedPolicy` (High 0, Medium 1, LowMedium 2, Low 6), con mínimo configurable
por tienda (por defecto 1: un bloque Supra es final).

**Pagos tardíos.** La dirección se sigue consultando 7 días desde la creación de la factura aunque
haya expirado; el pago se registra igual y el comercio lo ve en la factura. Pasados los 7 días deja
de consultarse (límite documentado).

## 8. Datos

```
SupraStoreSettings  StoreId (PK), Enabled, MinConfirmations, UpdatedAt
SupraAddress        Id (PK), StoreId, Address (unique con StoreId), InvoiceId (nullable),
                    StartBlockHeight, AllocatedAt
```

El pool "libre" = `InvoiceId IS NULL`. La asignación usa transacción + índice único; si dos
facturas corren a la vez, una falla y reintenta con la siguiente. Una dirección asignada no vuelve
a estar libre nunca.

## 9. Seguridad y privacidad

- Sin claves privadas ni semillas en el plugin ni en la BD. El pool son direcciones públicas.
- El RPC público ve las direcciones que consulta: quien opere el nodo puede correlacionar
  direcciones de factura. Mitigación: RPC URL configurable (nodo propio o proveedor de confianza),
  documentado en el README.
- El precio depende del oráculo de Supra; se valida frescura por timestamp.
- El único dato sensible de usuario es la dirección de cobro, que ya es pública on-chain.

## 10. Errores y límites conocidos

- RPC caído: se loguea y se reintenta el siguiente tick; no se pierde estado.
- Pool agotado: nuevas facturas no pueden elegir Supra; aviso visible en la página de la tienda.
- Dirección consumida por factura impaga: el pool baja aunque no haya pago; aviso al 20 % restante.
- Depósito duplicado del mismo tx a la misma dirección: la clave
  `(txHash, coinType, monto, cuenta)` lo deduplica. Dos depósitos idénticos en el mismo tx al mismo
  destino se cuentan una vez (los eventos de módulo no traen guid propio).
- Migración CoinStore→FA activada por gobernanza: el poller se detiene con error claro; requiere
  actualizar el plugin.
- Pago parcial: BTCPay acumula pagos y no liquida hasta cubrir el monto.
- Pago después de 7 días: la dirección ya no se consulta; queda visible en el explorer pero el plugin
  no lo acredita.
- `shortcut:` polling por dirección (1 request por factura activa y tick); migrar a escaneo de
  bloques por tienda si se superan ~100 facturas activas.
- `shortcut:` sin manejo de reorg; los bloques de Supra son finales al commitearse.
- Sin sweep automático: los fondos se quedan en las direcciones hasta que el comercio los mueva.

## 11. Testing

- Unitarios: parseo del oráculo (vectores fijos de la respuesta real), regla de precio, parseo de
  depósitos (fixtures de respuesta), deduplicación por `(txHash, coinType, monto, cuenta)`,
  confirmaciones/SpeedPolicy, guarda de feature flags 64/65, asignación concurrente del pool (dos
  asignaciones simultáneas → direcciones distintas), validación de direcciones del pool, y un vector
  de derivación del script (mnemónico conocido → direcciones esperadas) para garantizar que los
  fondos son recuperables.
- Integración: `SupraRpcClient` contra un handler HTTP falso; poller end-to-end con un
  `SupraRpcClient` falso y una BD de test.
- Manual en testnet: faucet → fondear una dirección del pool → factura → verificar
  processing → settled. Documentado en el README.
- No hay regtest de Supra; la integración real es testnet.

## 12. Empaquetado

- `BTCPayServer.Plugins.Supra.json` con id, nombre, versión y dependencia `BTCPayServer >= 2.3.7`.
- Sin fragmento de docker-compose: no hace falta nodo.
- README en inglés (instalación, generación del pool, RPC propio, limitaciones) y el repo con
  submódulo de BTCPay como la plantilla oficial.

## 13. Decisiones que quedan al builder

- Contenido del QR: dirección sola (`0x…`). No hay esquema de pago URI documentado para Supra ni
  StarKey, así que no se inventa uno; el monto se muestra aparte en el checkout.
- Forma de la página de configuración (controlador MVC + Razor propio vs. settings genéricos).
- Estrategia de alerta de pool bajo (banner vs. log) y umbral.

## 15. Conformidad con el estándar de plugins de BTCPay

Base: plantilla oficial `btcpayserver-plugin-template`, .NET 10, `BaseBTCPayServerPlugin` con
`PluginDependency`, submódulo de BTCPay, tests propios y JSON de metadata. Puntos de extensión
públicos, sin tocar el core:

| Pieza | Estándar usado | Referencia |
|---|---|---|
| Entrada del plugin | `BaseBTCPayServerPlugin` + `Execute(IServiceCollection)` | plantilla oficial |
| Red/moneda | `AddBTCPayNetwork` con `BTCPayNetworkBase` | plugin de Monero |
| Método de pago | `IPaymentMethodHandler` + `PaymentTypes.CHAIN` | Monero |
| Checkout | `IPaymentLinkExtension` + `ICheckoutModelExtension` reusando el body del core | Monero |
| Detección | hosted service + `PaymentService` / `InvoiceNeedUpdateEvent` / `SpeedPolicy` | Monero |
| Precio | `IRateProvider` + `AddRateProvider` + `DefaultRateRules` | extension point oficial (PR #4551) |
| Datos y UI | `AddPluginDbContext`, `AddUIExtension`, Razor propio | docs de plugins |

Desviaciones deliberadas:

1. **Sin fragmento de docker-compose ni nodo obligatorio.** La guía de altcoins asume un daemon;
   Supra se lee por RPC público keyless. El límite del RPC público es por IP, **no publicado** y
   responde `429` al excederse, así que el poller espacia los ticks y aplica backoff. Límite
   reportado por el operador: ~20 req/s por IP (no publicado). Con tick de 30 s y 2 requests por
   factura activa, 100 facturas ≈ 6.7 req/s; el techo práctico ronda las 300 facturas activas. El
   RPC es configurable (`BTCPAY_SUPRA_RPC_URL`) para apuntar a un nodo propio o a un proveedor pago
   cuando el comercio tenga muchas facturas o no quiera que un tercero vea sus direcciones. Si el
   Plugin Builder exige el fragmento para el listado, se agrega después con la imagen oficial de
   nodo de Supra.
2. **Pool de direcciones en vez de `create_address` de un wallet RPC.** Supra no expone wallet RPC y
   derivar en el plugin exigiría custodiar la semilla. Las direcciones las genera la wallet del
   comercio (misma derivación que el SDK) y el plugin nunca ve claves.
3. **Sin regtest.** La verificación end-to-end es manual en testnet; los tests automáticos usan
   fixtures y un RPC falso.

## 14. Criterios de aceptación

1. Una tienda en testnet activa Supra, pega 3 direcciones y crea una factura de 10 USD.
2. La factura muestra monto en SUPRA (precio del oráculo), dirección y QR.
3. Al enviar el monto exacto, la factura pasa a processing y luego a settled según el SpeedPolicy.
4. Un pago parcial deja la factura pendiente con el saldo restante.
5. Con el pool vacío, la creación de factura falla con mensaje claro y el resto de BTCPay sigue funcionando.
6. `dotnet test` pasa; el plugin se instala desde el Plugin Builder sin tocar core.
