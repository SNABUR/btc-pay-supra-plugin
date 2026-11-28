# Supra Payments Plugin for BTCPay Server — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Un plugin de BTCPay Server que agrega "SUPRA" como método de pago on-chain, con una dirección única por factura tomada de un pool del comercio, precio desde el oráculo nativo de Supra y liquidación por confirmaciones.

**Architecture:** Plugin .NET 10 sobre la plantilla oficial de BTCPay, sin tocar el core. Registra una red `BTCPayNetworkBase`, un `IPaymentMethodHandler` que asigna direcciones del pool, un `IRateProvider` que cotiza SUPRA_BTC desde el oráculo on-chain, y un hosted service que consulta depósitos por RPC y registra pagos con `PaymentService`. Sin claves privadas, sin nodo propio, sin docker fragment.

**Tech Stack:** C# / .NET 10, ASP.NET Core MVC + Razor, EF Core (PostgreSQL), xUnit, System.Text.Json, Node/TypeScript para la herramienta de generación de direcciones, RPC público de Supra L1.

**Spec:** `docs/superpowers/specs/2026-11-28-supra-payments-plugin-design.md`

## Global Constraints

- .NET 10 (`net10.0`); el proyecto referencia `submodules/btcpayserver/BTCPayServer/BTCPayServer.csproj`.
- `PluginDependency` con `BTCPayServer` >= el tag del submódulo (se lee con `git -C submodules/btcpayserver describe --tags --abbrev=0`).
- `CryptoCode = "SUPRA"`, `Divisibility = 8`. Los montos on-chain son quants (1e8 = 1 SUPRA).
- Precio: pares del oráculo `SUPRA_USDT = 500` y `BTC_USDT = 0`, ambos con 18 decimales; se descarta un precio con timestamp de más de 5 minutos o valor <= 0.
- Reglas de tasa: `SUPRA_X = SUPRA_BTC * BTC_X` y `SUPRA_BTC = supraoracle(SUPRA_BTC)`. Id del proveedor: `supraoracle`.
- Direcciones: regex `^0x[0-9a-f]{64}$` (minúsculas). Se aceptan y normalizan a minúsculas al importar.
- Una dirección asignada no se reutiliza nunca.
- Tick del poller: 30 s; backoff ante `429` de 30 s a 5 min; se monitorean facturas creadas en los últimos 7 días.
- Sin claves privadas ni semillas en el plugin ni en la base de datos.
- La BD del plugin es PostgreSQL (`BasePluginDbContext<T>`); no usar InMemory/SQLite.
- Tests: `dotnet test tests/BTCPayServer.Plugins.Supra.Tests/BTCPayServer.Plugins.Supra.Tests.csproj`.

## Review Focus

Estas son las formas en que el software puede hacer daño aunque los tests "pasen":

1. Dirección importada con historial previo: un depósito anterior a `StartBlockHeight` no debe acreditar la factura.
2. Precio del oráculo viejo o en cero: la factura no debe crearse con una tasa inventada.
3. Pool agotado en medio del checkout: la creación de factura falla con un error claro y los otros métodos siguen funcionando.
4. RPC con `429`, timeout o caído: no se pierde estado y se reintenta en el siguiente tick.
5. Migración CoinStore→FA activa por gobernanza: el poller se detiene con error explícito en vez de no ver pagos.

---

### Task 1: Andamiaje del plugin y red SUPRA

**Files:**
- Create (por clonación): todo el árbol de la plantilla oficial
- Modify: `src/BTCPayServer.Plugins.Supra/BTCPayServer.Plugins.Supra.csproj`
- Create: `src/BTCPayServer.Plugins.Supra/SupraNetwork.cs`
- Modify: `src/BTCPayServer.Plugins.Supra/Plugin.cs`
- Create: `src/BTCPayServer.Plugins.Supra/BTCPayServer.Plugins.Supra.json`
- Delete: controlador, vistas y páginas de ejemplo de la plantilla
- Test: `tests/BTCPayServer.Plugins.Supra.Tests/SupraNetworkTests.cs`

**Interfaces:**
- Produces: `SupraNetwork : BTCPayNetworkBase` (ctor sin parámetros, `CryptoCode`, `DisplayName`, `Divisibility`, `CryptoImagePath`, `DefaultRateRules`).

- [ ] **Step 1: Traer la plantilla oficial al repo**

El repo ya es un repo git con `docs/` commiteado, así que no se puede clonar encima. Copiar el
árbol sin `.git` y agregar BTCPay como submódulo en el tag estable más reciente (v2.4.7 al escribir
este plan):

```bash
git clone --depth 1 https://github.com/btcpayserver/btcpayserver-plugin-template.git /tmp/opencode/supra-template
rsync -a --exclude .git --exclude submodules --exclude .gitmodules /tmp/opencode/supra-template/ ./
git submodule add --depth 1 --branch v2.4.7 https://github.com/btcpayserver/btcpayserver submodules/btcpayserver
```

- [ ] **Step 2: Renombrar la plantilla**

Usar el script del README de la plantilla, con:

```bash
PLUGIN_NAME="BTCPayServer.Plugins.Supra"
OLD_NAME="BTCPayServer.Plugins.Template"
AREA_NAME="Supra"
OLD_AREA="TemplateArea"
git grep -l -z "$OLD_NAME" -- . ':!submodules' | xargs -0 perl -pi -e 's/\Q$ENV{OLD_NAME}\E/$ENV{PLUGIN_NAME}/g'
git mv "src/$OLD_NAME" "src/$PLUGIN_NAME"
git mv "src/$PLUGIN_NAME/$OLD_NAME.csproj" "src/$PLUGIN_NAME/$PLUGIN_NAME.csproj"
git mv "src/$PLUGIN_NAME/Plugins/$OLD_AREA" "src/$PLUGIN_NAME/Plugins/$AREA_NAME"
perl -pi -e 's/\Q"$ENV{OLD_AREA}"\E/"$ENV{AREA_NAME}"/' "src/$PLUGIN_NAME/Plugin.cs"
git mv "tests/$OLD_NAME.Tests" "tests/$PLUGIN_NAME.Tests"
git mv "tests/$PLUGIN_NAME.Tests/$OLD_NAME.Tests.csproj" "tests/$PLUGIN_NAME.Tests/$PLUGIN_NAME.Tests.csproj"
git mv "$OLD_NAME.slnx" "$PLUGIN_NAME.slnx"
```

Borrar el ejemplo de la plantilla (controlador, vistas y tests de ejemplo), dejando el proyecto vacío salvo `Plugin.cs` y `Resources`:

```bash
rm -f src/BTCPayServer.Plugins.Supra/TemplateController.cs
rm -rf src/BTCPayServer.Plugins.Supra/Views
rm -f tests/BTCPayServer.Plugins.Supra.Tests/PluginTests.cs
```

En `tests/BTCPayServer.Plugins.Supra.Tests/BTCPayServer.Plugins.Supra.Tests.csproj`, borrar el
`ProjectReference` a `submodules/btcpayserver/BTCPayServer.Tests` (no lo usamos y hace lento el
test run).

- [ ] **Step 3: Escribir el test de la red**

```csharp
namespace BTCPayServer.Plugins.Supra.Tests;

public class SupraNetworkTests
{
    [Fact]
    public void SupraNetworkIsConfigured()
    {
        var network = new SupraNetwork();
        Assert.Equal("SUPRA", network.CryptoCode);
        Assert.Equal("Supra", network.DisplayName);
        Assert.Equal(8, network.Divisibility);
        Assert.Contains("SUPRA_X = SUPRA_BTC * BTC_X", network.DefaultRateRules);
        Assert.Contains("SUPRA_BTC = supraoracle(SUPRA_BTC)", network.DefaultRateRules);
    }
}
```

- [ ] **Step 4: Correr el test y ver que falla**

Run: `dotnet test tests/BTCPayServer.Plugins.Supra.Tests/BTCPayServer.Plugins.Supra.Tests.csproj --filter SupraNetworkIsConfigured`
Expected: FAIL porque `SupraNetwork` no existe.

- [ ] **Step 5: Implementar la red y registrarla**

`SupraNetwork.cs`:

```csharp
namespace BTCPayServer.Plugins.Supra;

public class SupraNetwork : BTCPayNetworkBase
{
    public SupraNetwork()
    {
        CryptoCode = "SUPRA";
        DisplayName = "Supra";
        Divisibility = 8;
        CryptoImagePath = "Resources/supra.svg";
        DefaultRateRules =
        [
            "SUPRA_X = SUPRA_BTC * BTC_X",
            "SUPRA_BTC = supraoracle(SUPRA_BTC)"
        ];
    }
}
```

En `Plugin.cs`, dentro de `Execute(IServiceCollection services)`:

```csharp
var network = new SupraNetwork();
var pmi = PaymentTypes.CHAIN.GetPaymentMethodId(network.CryptoCode);
services.AddDefaultPrettyName(pmi, network.DisplayName);
services.AddBTCPayNetwork(network)
    .AddTransactionLinkProvider(pmi, new DefaultTransactionLinkProvider(
        chainName == ChainName.Mainnet
            ? "https://suprascan.io/txn/{0}"
            : "https://testnet.suprascan.io/txn/{0}"));
```

`chainName` se obtiene del mismo modo que en el plugin de Monero (`PluginServiceCollection.BootstrapServices.GetRequiredService<NBXplorerNetworkProvider>().NetworkType`). Copiar los `using` de `MoneroPlugin.cs`. Agregar `Resources/supra.svg` (un SVG simple con la S de Supra; cualquier placeholder válido sirve para el primer commit).

El tag del submódulo se lee con:

```bash
git -C submodules/btcpayserver describe --tags --abbrev=0
```

En `Plugin.cs` ajustar `Version => new(1, 0, 0)` y `Dependencies` a ese tag. En el
`.csproj`, `Product` = `Supra Payments`, `Description` = `Accept SUPRA payments on BTCPay Server`,
`Version` = `1.0.0`.

- [ ] **Step 6: Correr el test y ver que pasa**

Run: `dotnet test tests/BTCPayServer.Plugins.Supra.Tests/BTCPayServer.Plugins.Supra.Tests.csproj --filter SupraNetworkIsConfigured`
Expected: PASS.

- [ ] **Step 7: Compilar y commitear**

```bash
dotnet build src/BTCPayServer.Plugins.Supra/BTCPayServer.Plugins.Supra.csproj
git add -A
git commit -m "feat: scaffold Supra plugin and register SUPRA network"
```

---

### Task 2: Cliente RPC (precio del oráculo y altura de bloque)

**Files:**
- Create: `src/BTCPayServer.Plugins.Supra/Services/SupraRpcOptions.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Services/SupraRpcClient.cs`
- Test: `tests/BTCPayServer.Plugins.Supra.Tests/SupraRpcClientTests.cs`

**Interfaces:**
- Produces:
  - `record SupraRpcOptions(string RpcUrl, string OracleModule)`
  - `record SupraDeposit(string TxHash, long BlockHeight, decimal Amount)`
  - `SupraRpcClient(IHttpClientFactory httpClientFactory, SupraRpcOptions options, ILogger<SupraRpcClient> logger)` con
    `Task<decimal?> GetSupraBtcAsync(CancellationToken ct)` y
    `Task<long> GetBlockHeightAsync(CancellationToken ct)`.

- [ ] **Step 1: Escribir los tests**

Respuestas reales verificadas el 2026-11-28 (usarlas como fixtures):

```csharp
public class SupraRpcClientTests
{
    private const string Oracle = "0xe3948c9e3a24c51c4006ef2acc44606055117d021158f320062df099c4a94150::supra_oracle_storage";
    private static readonly long NowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static SupraRpcClient Client(Func<HttpRequestMessage, string, HttpResponseMessage> respond)
        => new(new FakeFactory(new HttpClient(new FakeHandler(respond))),
            new SupraRpcOptions("https://rpc.test", Oracle),
            NullLogger<SupraRpcClient>.Instance);

    [Fact]
    public async Task GetSupraBtcAsync_DividesSupraUsdByBtcUsd()
    {
        var client = Client((req, body) =>
        {
            var pair = body.Contains("\"arguments\":[500]") ? 500 : 0;
            var price = pair == 500 ? "116700000000000" : "59436650000000000000000";
            return Json($$"""{"result":["{{price}}",18,"{{NowMs}}","{{NowMs}}"]}""");
        });
        var result = await client.GetSupraBtcAsync(CancellationToken.None);
        Assert.NotNull(result);
        Assert.InRange(result!.Value, 0.0001167m / 59436.65m * 0.999m, 0.0001167m / 59436.65m * 1.001m);
    }

    [Fact]
    public async Task GetSupraBtcAsync_ReturnsNullWhenPriceIsStale()
    {
        var stale = NowMs - (long)TimeSpan.FromMinutes(6).TotalMilliseconds;
        var client = Client((_, _) => Json($$"""{"result":["116700000000000",18,"{{stale}}","{{stale}}"]}"""));
        Assert.Null(await client.GetSupraBtcAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetSupraBtcAsync_ReturnsNullWhenHttpFails()
    {
        var client = Client((_, _) => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        Assert.Null(await client.GetSupraBtcAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetBlockHeightAsync_ReadsHeaderHeight()
    {
        var client = Client((_, _) => Json("""{"header":{"height":60349632}}"""));
        Assert.Equal(60349632, await client.GetBlockHeightAsync(CancellationToken.None));
    }
}
```

`FakeHandler` es un `HttpMessageHandler` mínimo que captura el body del request (agregarlo al mismo archivo de tests).

- [ ] **Step 2: Correr y ver que fallan**

Run: `dotnet test ... --filter SupraRpcClientTests`
Expected: FAIL porque `SupraRpcClient` no existe.

- [ ] **Step 3: Implementar `SupraRpcClient`**

`GetSupraBtcAsync`: dos `POST {RpcUrl}/rpc/v3/view` con
`{"function":"{OracleModule}::get_price","type_arguments":[],"arguments":[500|0]}`; parsear
`result[0]` (string decimal, invariant) y `result[2]` (ms). Devuelve `null` si:
respuesta no 2xx, JSON inválido, precio <= 0, o `UtcNow - timestamp > 5 min` en cualquiera de los dos.
Devuelve `supraUsd / btcUsd` redondeado a 18 decimales.

`GetBlockHeightAsync`: `GET {RpcUrl}/rpc/v3/block` → `header.height`.

Usar `System.Text.Json`; no lanzar en error, devolver `null`/`0` y loguear vía `ILogger<SupraRpcClient>` (agregarlo al ctor).

- [ ] **Step 4: Correr y ver que pasan**

Run: `dotnet test ... --filter SupraRpcClientTests`
Expected: PASS.

- [ ] **Step 5: Registrar opciones y cliente en `Plugin.cs`**

```csharp
var rpcUrl = configuration.GetOrDefault<string>("BTCPAY_SUPRA_RPC_URL", null)
             ?? (chainName == ChainName.Mainnet
                 ? "https://rpc-mainnet.supra.com"
                 : "https://rpc-testnet.supra.com");
var oracleModule = chainName == ChainName.Mainnet
    ? "0xe3948c9e3a24c51c4006ef2acc44606055117d021158f320062df099c4a94150::supra_oracle_storage"
    : "0x5615001f63d3223f194498787647bb6f8d37b8d1e6773c00dcdd894079e56190::supra_oracle_storage";
services.AddSingleton(new SupraRpcOptions(rpcUrl, oracleModule));
services.AddHttpClient("supra", c => c.Timeout = TimeSpan.FromSeconds(20));
services.AddSingleton(sp => new SupraRpcClient(
    sp.GetRequiredService<IHttpClientFactory>(),
    sp.GetRequiredService<SupraRpcOptions>(),
    sp.GetRequiredService<ILogger<SupraRpcClient>>()));
```

`configuration` sale de `PluginServiceCollection.BootstrapServices` igual que en Monero.

- [ ] **Step 6: Commit**

```bash
git add -A && git commit -m "feat: add Supra RPC client for oracle price and block height"
```

---

### Task 3: Rate provider

**Files:**
- Create: `src/BTCPayServer.Plugins.Supra/Services/SupraOracleRateProvider.cs`
- Modify: `src/BTCPayServer.Plugins.Supra/Plugin.cs`
- Test: `tests/BTCPayServer.Plugins.Supra.Tests/SupraOracleRateProviderTests.cs`

**Interfaces:**
- Consumes: `SupraRpcClient.GetSupraBtcAsync`.
- Produces: `SupraOracleRateProvider(SupraRpcClient client, SupraRpcOptions options) : IRateProvider` con
  `RateSourceInfo.Id == "supraoracle"`.

- [ ] **Step 1: Escribir el test**

```csharp
[Fact]
public async Task ReturnsOneSupraBtcPairAndCachesIt()
{
    var calls = 0;
    var client = new SupraRpcClient(new FakeFactory(new HttpClient(new FakeHandler((_, _) =>
    {
        Interlocked.Increment(ref calls);
        return Json($$"""{"result":["116700000000000",18,"{{NowMs}}","{{NowMs}}"]}""");
    })), new SupraRpcOptions("https://rpc.test", Oracle), NullLogger<SupraRpcClient>.Instance);

    var provider = new SupraOracleRateProvider(client, new SupraRpcOptions("https://rpc.test", Oracle));
    var rates = await provider.GetRatesAsync(CancellationToken.None);
    Assert.Single(rates);
    Assert.Equal("SUPRA_BTC", rates[0].CurrencyPair.ToString());
    await provider.GetRatesAsync(CancellationToken.None);
    Assert.Equal(2, calls); // dos vistas por la primera consulta, cero por la cacheada
}
```

- [ ] **Step 2: Correr y ver que falla**

- [ ] **Step 3: Implementar**

`RateSourceInfo => new("supraoracle", "Supra Oracle", rpcUrl)`; `GetRatesAsync` devuelve
`[new PairRate(CurrencyPair.Parse("SUPRA_BTC"), new BidAsk(value))]`, o `Array.Empty<PairRate>()`
si el cliente devuelve `null`. Cachear 60 s con un `SemaphoreSlim` para que no haya dos fetch
simultáneos.

Registrar en `Plugin.cs`: `services.AddRateProvider<SupraOracleRateProvider>();`.

- [ ] **Step 4: Correr y ver que pasa**
- [ ] **Step 5: Commit** — `feat: price SUPRA from Supra oracle`

---

### Task 4: Datos, pool de direcciones y parser

**Files:**
- Create: `src/BTCPayServer.Plugins.Supra/Data/SupraDbContext.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Data/SupraAddress.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Data/SupraStoreSettings.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Data/Migrations/*` (generadas)
- Create: `src/BTCPayServer.Plugins.Supra/Services/ISupraAddressStore.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Services/EfSupraAddressStore.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Services/SupraAddressPool.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Services/SupraAddressParser.cs`
- Modify: `src/BTCPayServer.Plugins.Supra/Plugin.cs` (`AddPluginDbContext<SupraDbContext>()`)
- Modify: `src/BTCPayServer.Plugins.Supra/BTCPayServer.Plugins.Supra.csproj` (descomentar `Microsoft.EntityFrameworkCore.Design` y `Npgsql.EntityFrameworkCore.PostgreSQL`)
- Test: `tests/BTCPayServer.Plugins.Supra.Tests/SupraPoolTests.cs`

**Interfaces:**
- Consumes: `SupraRpcClient.GetBlockHeightAsync`.
- Produces:
  - `class SupraAddress { long Id; string StoreId; string Address; string? InvoiceId; long? StartBlockHeight; DateTimeOffset AllocatedAt; }`
    (entidad EF; `Address` único por tienda).
  - `interface ISupraAddressStore { Task<SupraAddress?> TryAllocateAsync(string storeId, string invoiceId, long startBlockHeight, CancellationToken ct); Task<int> CountFreeAsync(string storeId, CancellationToken ct); Task<(int Imported, int Skipped)> ImportAsync(string storeId, IReadOnlyList<string> addresses, CancellationToken ct); }`
  - `SupraAddressPool(ISupraAddressStore store, SupraRpcClient rpc, ILogger<SupraAddressPool> logger).AllocateAsync(string storeId, string invoiceId, CancellationToken ct) : Task<SupraAddress>`
  - `SupraAddressParser.Parse(string text) : IReadOnlyList<string>` (lanza `FormatException` con las líneas inválidas).

- [ ] **Step 1: Escribir los tests del parser y del pool**

```csharp
[Fact]
public void ParserNormalizesAndDedupes()
{
    var list = SupraAddressParser.Parse($"0x{new string('a', 64)}\n\n  0x{new string('A', 64)}  \n");
    Assert.Single(list);
    Assert.Equal("0x" + new string('a', 64), list[0]);
}

[Fact]
public void ParserRejectsBadAddress()
{
    var ex = Assert.Throws<FormatException>(() => SupraAddressParser.Parse("0x123"));
    Assert.Contains("0x123", ex.Message);
}

[Fact]
public async Task PoolRetriesOnConflict()
{
    var store = new FakeStore(null, null, new SupraAddress
    {
        StoreId = "s1", Address = "0x" + new string('b', 64), InvoiceId = "inv", StartBlockHeight = 100
    });
    var pool = new SupraAddressPool(store, FakeRpc(100), NullLogger<SupraAddressPool>.Instance);
    var address = await pool.AllocateAsync("s1", "inv", CancellationToken.None);
    Assert.Equal(3, store.Attempts);
    Assert.Equal("inv", address.InvoiceId);
}

[Fact]
public async Task PoolThrowsWhenExhausted()
{
    var pool = new SupraAddressPool(new FakeStore(null, null, null), FakeRpc(100), NullLogger<SupraAddressPool>.Instance);
    await Assert.ThrowsAsync<PaymentMethodUnavailableException>(
        () => pool.AllocateAsync("s1", "inv", CancellationToken.None));
}
```

`FakeStore` implementa `ISupraAddressStore` devolviendo los valores en orden y contando `Attempts`.

- [ ] **Step 2: Correr y ver que fallan**

- [ ] **Step 3: Implementar entidades, parser y pool**

Parser: split por líneas, `Trim()`, ignorar vacías, `ToLowerInvariant()`, validar
`^0x[0-9a-f]{64}$`, deduplicar preservando orden; acumular las inválidas y lanzar una sola
`FormatException` que las nombre.

Pool: pide la altura con `SupraRpcClient.GetBlockHeightAsync` (si falla, usa `0` y loguea),
llama a `store.TryAllocateAsync` hasta 3 veces; si sigue `null` lanza
`PaymentMethodUnavailableException("Supra: no quedan direcciones en el pool")`.

Entidades:

```csharp
public class SupraAddress
{
    public long Id { get; set; }
    public string StoreId { get; set; } = "";
    public string Address { get; set; } = "";
    public string? InvoiceId { get; set; }
    public long? StartBlockHeight { get; set; }
    public DateTimeOffset AllocatedAt { get; set; }
}

public class SupraStoreSettings
{
    public string StoreId { get; set; } = "";
    public bool Enabled { get; set; }
    public int MinConfirmations { get; set; } = 1;
    public DateTimeOffset UpdatedAt { get; set; }
}
```

`SupraDbContext` con el patrón oficial de la doc de plugins (ctor con opciones + ctor sin
parámetros para `dotnet ef`, schema propio, tabla de historial única):

```csharp
[PluginDatabase("Supra_Migrations")]
public class SupraDbContext(DbContextOptions<SupraDbContext> options)
    : BasePluginDbContext<SupraDbContext>(options)
{
    public SupraDbContext() : this(new DbContextOptions<SupraDbContext>()) { }

    public DbSet<SupraAddress> Addresses { get; set; }
    public DbSet<SupraStoreSettings> Settings { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("SupraPlugin");
        modelBuilder.Entity<SupraAddress>()
            .HasIndex(a => new { a.StoreId, a.Address }).IsUnique();
        modelBuilder.Entity<SupraStoreSettings>().HasKey(s => s.StoreId);
    }
}
```

`EfSupraAddressStore` usa `IDbContextFactory<SupraDbContext>`: dentro de una transacción, toma
`OrderBy(a => a.Id).FirstOrDefaultAsync(a => a.StoreId == storeId && a.InvoiceId == null)`, setea
`InvoiceId`, `StartBlockHeight`, `AllocatedAt`, guarda; devuelve `null` si no hay libre o si el
`DbUpdateException` es por unicidad/concurrencia.

Registrar en `Plugin.cs` (singleton: el handler lo es y no puede capturar servicios scoped; el
store crea un contexto por unidad de trabajo):

```csharp
services.AddSingleton<ISupraAddressStore, EfSupraAddressStore>();
services.AddSingleton<SupraAddressPool>();
```

- [ ] **Step 4: Generar la migración**

Usar la versión de `Microsoft.EntityFrameworkCore.Design` (y `Npgsql.EntityFrameworkCore.PostgreSQL`)
que declare `BTCPayServer.Abstractions.csproj` en el tag del submódulo. El entorno docker de
desarrollo de BTCPay tiene que estar corriendo (el design-time apunta a `127.0.0.1:39372`):

```bash
dotnet ef migrations add InitialCreate \
    --project src/BTCPayServer.Plugins.Supra \
    --context SupraDbContext \
    --output-dir Data/Migrations
```

Después, como pide la doc de BTCPay: copiar los atributos de clase del `.Designer.cs` generado al
`.cs` de la migración, borrar el `.Designer.cs` y quitar el método `Down()`. Commitear migración y
snapshot junto con el modelo.

- [ ] **Step 5: Correr los tests y ver que pasan**

- [ ] **Step 6: Commit** — `feat: address pool and store settings storage`

---

### Task 5: Payment method handler

**Files:**
- Create: `src/BTCPayServer.Plugins.Supra/Payments/SupraPaymentMethodHandler.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Payments/SupraPaymentPromptDetails.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Payments/SupraPaymentData.cs`
- Modify: `src/BTCPayServer.Plugins.Supra/Plugin.cs`
- Test: `tests/BTCPayServer.Plugins.Supra.Tests/SupraPaymentMethodHandlerTests.cs`

**Interfaces:**
- Consumes: `SupraAddressPool.AllocateAsync`.
- Produces:
  - `SupraPaymentMethodHandler(SupraNetwork network, SupraAddressPool pool) : IPaymentMethodHandler`
  - `record SupraPaymentPromptDetails(string Address, long StartBlockHeight)`
  - `record SupraPaymentData(string TxHash, long BlockHeight, int Confirmations)`
  - `Task<SupraPaymentPromptDetails> PreparePromptAsync(string storeId, string invoiceId, CancellationToken ct)`

- [ ] **Step 1: Escribir el test**

```csharp
[Fact]
public async Task PreparePromptAllocatesAddress()
{
    var handler = NewHandler(new FakeStore(new SupraAddress
    {
        StoreId = "s1", Address = Addr, InvoiceId = null, StartBlockHeight = null
    }));
    var details = await handler.PreparePromptAsync("s1", "inv1", CancellationToken.None);
    Assert.Equal(Addr, details.Address);
    Assert.True(details.StartBlockHeight > 0);
}

[Fact]
public async Task PreparePromptThrowsWhenPoolEmpty()
{
    var handler = NewHandler(new FakeStore());
    await Assert.ThrowsAsync<PaymentMethodUnavailableException>(
        () => handler.PreparePromptAsync("s1", "inv1", CancellationToken.None));
}
```

- [ ] **Step 2: Correr y ver que fallan**
- [ ] **Step 3: Implementar**

`BeforeFetchingRates`: `context.Prompt.Currency = network.CryptoCode; context.Prompt.Divisibility = network.Divisibility;`.

`ConfigurePrompt`:

```csharp
var details = await PreparePromptAsync(context.Store.Id, context.InvoiceEntity.Id, CancellationToken.None);
context.Prompt.Currency = network.CryptoCode;
context.Prompt.Divisibility = network.Divisibility;
context.Prompt.Destination = details.Address;
context.Prompt.Details = JObject.FromObject(details, Serializer);
context.TrackedDestinations.Add(details.Address);
```

`PreparePromptAsync` llama `SupraAddressPool.AllocateAsync` y devuelve
`new SupraPaymentPromptDetails(address.Address, address.StartBlockHeight ?? 0)`. La excepción del
pool (`PaymentMethodUnavailableException`) se deja propagar para que BTCPay muestre el error.

Para el test, `NewHandler` construye el handler con un `FakeStore` y un `SupraRpcClient` cuyo
`FakeHandler` responde `{"header":{"height":100}}` a `/rpc/v3/block`.

`ParsePaymentMethodConfig` → `JObject`, `ParsePaymentPromptDetails`,
`ParsePaymentDetails` con `BlobSerializer.CreateSerializer().Serializer` (igual que Monero).

Registrar como en Monero:

```csharp
services.AddSingleton(provider =>
    (IPaymentMethodHandler)ActivatorUtilities.CreateInstance(
        provider, typeof(SupraPaymentMethodHandler), network));
```

- [ ] **Step 4: Correr y ver que pasan**
- [ ] **Step 5: Commit** — `feat: allocate a pool address per invoice`

---

### Task 6: Checkout y link de pago

**Files:**
- Create: `src/BTCPayServer.Plugins.Supra/Payments/SupraPaymentLinkExtension.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Payments/SupraCheckoutModelExtension.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Services/SupraConfirmationPolicy.cs`
- Modify: `src/BTCPayServer.Plugins.Supra/Plugin.cs`
- Test: `tests/BTCPayServer.Plugins.Supra.Tests/SupraPaymentLinkExtensionTests.cs`

**Interfaces:**
- Consumes: `SupraPaymentData` (confirmaciones), `SupraNetwork`.
- Produces: `SupraPaymentLinkExtension : IPaymentLinkExtension` (`GetPaymentLink` devuelve
  `prompt.Destination`), `SupraCheckoutModelExtension : ICheckoutModelExtension`, y
  `SupraConfirmationPolicy.StatusFor(int confirmations, SpeedPolicy speedPolicy, int minConfirmations) : PaymentStatus`.

- [ ] **Step 1: Escribir el test**

```csharp
[Fact]
public void LinkIsTheAddress()
{
    var network = new SupraNetwork();
    var ext = new SupraPaymentLinkExtension(PaymentTypes.CHAIN.GetPaymentMethodId("SUPRA"), network);
    var prompt = new PaymentPrompt { Destination = "0x" + new string('c', 64) };
    Assert.Equal(prompt.Destination, ext.GetPaymentLink(prompt, null));
}

[Theory]
[InlineData(0, SpeedPolicy.MediumSpeed, 1, PaymentStatus.Processing)]
[InlineData(1, SpeedPolicy.MediumSpeed, 1, PaymentStatus.Settled)]
[InlineData(1, SpeedPolicy.HighSpeed, 1, PaymentStatus.Settled)]
[InlineData(0, SpeedPolicy.HighSpeed, 1, PaymentStatus.Processing)]
public void PolicyHonorsMinConfirmations(int conf, SpeedPolicy speed, int min, PaymentStatus expected)
    => Assert.Equal(expected, SupraConfirmationPolicy.StatusFor(conf, speed, min));
```

- [ ] **Step 2: Correr y ver que falla**
- [ ] **Step 3: Implementar**

`SupraCheckoutModelExtension.ModifyCheckoutModel`: copiar el patrón de
`MoneroCheckoutModelExtension` — setear `context.Model.CheckoutBodyComponentName =
BitcoinCheckoutModelExtension.CheckoutBodyComponentName`, confirmaciones
(`ReceivedConfirmations`/`RequiredConfirmations` desde el pago más reciente con
`SupraPaymentData`) y `context.Model.InvoiceBitcoinUrl = paymentLinkExtension.GetPaymentLink(...)`.

Registrar ambas en `Plugin.cs` con `ActivatorUtilities.CreateInstance` y los parámetros
`network` + `pmi`, igual que Monero.

- [ ] **Step 4: Correr y ver que pasa**
- [ ] **Step 5: Commit** — `feat: show SUPRA address and QR in checkout`

---

### Task 7: Detección de depósitos

**Files:**
- Create: `src/BTCPayServer.Plugins.Supra/Services/SupraDepositMatcher.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Services/SupraFeatureFlags.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Services/SupraPaymentPoller.cs`
- Modify: `src/BTCPayServer.Plugins.Supra/Services/SupraRpcClient.cs` (agregar `GetDepositsAsync`)
- Modify: `src/BTCPayServer.Plugins.Supra/Plugin.cs` (`AddHostedService<SupraPaymentPoller>`)
- Test: `tests/BTCPayServer.Plugins.Supra.Tests/SupraDepositTests.cs`

**Interfaces:**
- Produces:
  - `Task<IReadOnlyList<SupraDeposit>> GetDepositsAsync(string address, CancellationToken ct)`
  - `Task<string?> GetFeatureFlagsAsync(CancellationToken ct)` (hex de `data.features`, o `null`).
  - `SupraDepositMatcher.NewDeposits(IEnumerable<SupraDeposit> fetched, long startBlockHeight, IReadOnlySet<string> existingKeys) : IReadOnlyList<SupraDeposit>`
    (clave `${TxHash}:${Amount}`)
  - Consume `SupraConfirmationPolicy.StatusFor(...)` (creada en Task 6).
  - `SupraFeatureFlags.SupraMigratedToFungibleAsset(string featuresHex) : bool` (bits 64/65).

- [ ] **Step 1: Escribir los tests**

```csharp
[Fact]
public void MatcherSkipsOldAndCountsOnce()
{
    var fetched = new[]
    {
        new SupraDeposit("0xaa", 99, 5m),   // anterior a la asignación
        new SupraDeposit("0xbb", 101, 7m),
        new SupraDeposit("0xbb", 101, 7m),  // misma tx y monto: duplicado
        new SupraDeposit("0xcc", 102, 3m)
    };
    var result = SupraDepositMatcher.NewDeposits(fetched, 100, new HashSet<string> { "0xcc:3" });
    Assert.Single(result);
    Assert.Equal("0xbb", result[0].TxHash);
}

[Fact]
public void FeatureFlagsDetectFaMigration()
{
    // 64 -> byte 8, bit 0 ; 65 -> byte 8, bit 1
    var flags = Convert.ToHexString(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0b0000_0011 }).ToLowerInvariant();
    Assert.True(SupraFeatureFlags.SupraMigratedToFungibleAsset(flags));
    Assert.False(SupraFeatureFlags.SupraMigratedToFungibleAsset(Convert.ToHexString(new byte[9]).ToLowerInvariant()));
}

[Fact]
public async Task ClientThrowsRateLimitedOn429()
{
    var client = new SupraRpcClient(
        new FakeFactory(new HttpClient(new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.TooManyRequests)))),
        new SupraRpcOptions("https://rpc.test", Oracle), NullLogger<SupraRpcClient>.Instance);
    await Assert.ThrowsAsync<SupraRateLimitedException>(
        () => client.GetDepositsAsync("0x" + new string('d', 64), CancellationToken.None));
}
```

- [ ] **Step 2: Correr y ver que fallan**
- [ ] **Step 3: Implementar el cliente de depósitos**

`GetDepositsAsync`: `GET {RpcUrl}/rpc/v4/accounts/{address}/coin_transactions?count=20&ascending=false`.
Por cada transacción con `status == "Success"`, leer `block_header.height` y en
`output.Move.events` los `0x1::coin::CoinDeposit` con `data.account == address` y
`data.coin_type == "0x1::supra_coin::SupraCoin"`; monto = `data.amount / 1e8m` (invariant).
Devolver `TxHash` = `hash`. En `429` lanzar `SupraRateLimitedException` (clase propia) para que el
poller aplique backoff; en otros errores, devolver lista vacía y loguear.

`GetFeatureFlagsAsync`: `GET {RpcUrl}/rpc/v3/accounts/0x1/resources/0x1::features::Features` →
`data.features` (hex). `null` en error.

- [ ] **Step 4: Implementar el poller**

`BackgroundService` con bucle `while (!stoppingToken.IsCancellationRequested)`: esperar 30 s (o el
backoff actual), tomar `invoiceRepository.GetMonitoredInvoices(pmi)` filtrado a
`Created <= 7 días`, para cada una obtener la dirección desde el prompt details y llamar
`GetDepositsAsync`; pasar por `SupraDepositMatcher` con las claves de los pagos existentes
(`GetPayments(false)` + `handler.ParsePaymentDetails`). El `MinConfirmations` de cada tienda se lee
con `IDbContextFactory<SupraDbContext>` (default 1 si no hay fila).

Por cada depósito nuevo, `PaymentService.AddPayment` con
`PaymentData { Id = TxHash, Amount, Currency = "SUPRA", Status = policy.StatusFor(...), Created = UtcNow, InvoiceDataId }.Set(invoice, handler, new SupraPaymentData(TxHash, BlockHeight, Confirmations))`
y publicar `ReceivedPayment`.

Por cada depósito ya registrado, recalcular confirmaciones
(`(await GetBlockHeightAsync()) - deposit.BlockHeight + 1`) y, si el nuevo estado difiere, actualizar
`PaymentEntity.Status` y `PaymentEntity.Details`, acumular y llamar `PaymentService.UpdatePayments`
al final del tick; publicar `InvoiceNeedUpdateEvent` por factura actualizada. Sin este paso la
factura se queda en `Processing` para siempre.

Confirmaciones por pago = `alturaActual - deposit.BlockHeight + 1`.

Al arrancar, leer las features 64 y 65 (`GET /rpc/v3/accounts/0x1/resources/0x1::features::Features`,
byte/bit) y si alguna está encendida, loguear error y no procesar (Review Focus 5).

- [ ] **Step 5: Correr los tests y ver que pasan**
- [ ] **Step 6: Commit** — `feat: detect SUPRA deposits and settle invoices`

---

### Task 8: Página de configuración de la tienda

**Files:**
- Create: `src/BTCPayServer.Plugins.Supra/Controllers/SupraStoreController.cs`
- Create: `src/BTCPayServer.Plugins.Supra/ViewModels/SupraSettingsViewModel.cs`
- Create: `src/BTCPayServer.Plugins.Supra/Views/Supra/Settings.cshtml`
- Modify: `src/BTCPayServer.Plugins.Supra/Plugin.cs` (`AddUIExtension("store-nav", "/Views/Supra/StoreNavSupraExtension.cshtml")` y la página)
- Create: `src/BTCPayServer.Plugins.Supra/Views/Shared/StoreNavSupraExtension.cshtml`

**Interfaces:**
- Consumes: `ISupraAddressStore`, `SupraAddressParser`.
- Produces: ruta `stores/{storeId}/supra` (GET/POST).

- [ ] **Step 1: Implementar el controlador**

`[Authorize(Policy = Policies.CanModifyStoreSettings, AuthenticationSchemes = AuthenticationSchemes.Cookie)]`,
`[Route("stores/{storeId}/supra")]`. GET: carga settings + `CountFreeAsync` + últimas 10
direcciones asignadas. POST: valida con `SupraAddressParser.Parse`, `ImportAsync`, guarda
`Enabled`/`MinConfirmations`, redirect con `StatusMessage`.

- [ ] **Step 2: Implementar la vista**

Formulario con checkbox "Enabled", número "MinConfirmations" (default 1), textarea para el pool,
contador de direcciones libres/usadas y aviso si quedan menos del 20 %.

- [ ] **Step 3: Compilar y commitear**

Run: `dotnet build src/BTCPayServer.Plugins.Supra/BTCPayServer.Plugins.Supra.csproj`
Expected: OK. La página se verifica en la Task 10 (no hay test automatizado de UI).

```bash
git add -A && git commit -m "feat: store settings page for SUPRA address pool"
```

---

### Task 9: Herramienta de generación de direcciones y README

**Files:**
- Create: `tools/generate-addresses.ts`
- Create: `tools/package.json`
- Create: `README.md`
- Create: `src/BTCPayServer.Plugins.Supra/BTCPayServer.Plugins.Supra.json`

**Interfaces:**
- Produce: `node tools/generate-addresses.ts --mnemonic "<24 palabras>" --count 100` imprime
  direcciones (una por línea). `--selftest` verifica un vector fijo.

- [ ] **Step 1: Implementar la derivación**

Copiar `deriveSupraWallet` de `/mnt/DATOS-E/indexer_and_bot_telegram/hd_wallet/src/chains/supra.ts`:
SLIP-0010 ed25519, path `m/44'/637'/{i}'/0'/0'`, dirección
`0x` + hex(`sha3_256(pubkey ‖ 0x00)`). Dependencias: `@scure/bip39`, `@noble/curves`,
`@noble/hashes`, `tsx`. **No** imprimir claves privadas.

- [ ] **Step 2: Agregar el autotest**

`--selftest` deriva el índice 0 de un mnemónico fijo y compara contra una dirección conocida
generada con `supra-l1-sdk`. El mnemónico y la dirección esperada quedan en el script.

- [ ] **Step 3: Correr el autotest**

Run: `cd tools && npx tsx generate-addresses.ts --selftest`
Expected: `OK` y exit code 0.

- [ ] **Step 4: README y metadata**

README en inglés: instalación (Plugin Builder o copiar el DLL), cómo generar y cargar el pool,
`BTCPAY_SUPRA_RPC_URL`, mainnet/testnet, limitaciones (sin sweep, sin FA, RPC público ve las
direcciones, facturas ≤7 días). `BTCPayServer.Plugins.Supra.json` con id, nombre, versión,
dependencia de BTCPay y descripción.

- [ ] **Step 5: Commit** — `feat: address generation tool and docs`

---

### Task 10: Verificación en testnet

**Files:** ninguno (checklist manual; se documenta el resultado en `README.md` o en el PR)

- [ ] **Step 1: Levantar BTCPay con el plugin**

```bash
dotnet build src/BTCPayServer.Plugins.Supra/BTCPayServer.Plugins.Supra.csproj
# arrancar BTCPay desde submodules/btcpayserver con:
#   BTCPAY_NETWORK=testnet
#   BTCPAY_SUPRA_RPC_URL=https://rpc-testnet.supra.com
#   DEBUG_PLUGINS=<ruta absoluta a bin/Debug/net10.0/BTCPayServer.Plugins.Supra.dll>
```

- [ ] **Step 2: Generar y cargar direcciones**

`npx tsx tools/generate-addresses.ts --mnemonic "<test>" --count 5`, cargar en
`stores/<id>/supra`, verificar el contador.

- [ ] **Step 3: Factura y pago**

Crear una factura de 1 USD, verificar monto en SUPRA, dirección y QR. Fondear una dirección con el
faucet de testnet y enviar el monto exacto con StarKey/CLI a la dirección de la factura. Verificar
`processing` → `settled`.

- [ ] **Step 4: Casos de borde**

- Pool vacío → la creación de factura falla con el mensaje esperado y BTC sigue funcionando.
- Pago parcial → la factura queda pendiente con el saldo restante.
- RPC inalcanzable (URL inválida) → el plugin loguea y no rompe el checkout.
- Dirección con historial previo → no se acredita nada anterior a la asignación.

- [ ] **Step 5: Registrar el resultado y commitear**

```bash
git add -A && git commit -m "docs: record testnet acceptance run"
```
