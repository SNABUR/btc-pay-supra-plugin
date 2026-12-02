#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace BTCPayServer.Plugins.Supra.Services;

public class SupraRateLimitedException() : Exception("Supra RPC rate limited (429)");

public class SupraRpcClient(IHttpClientFactory httpClientFactory, SupraRpcOptions options, ILogger<SupraRpcClient> logger)
{
    private const int SupraUsdPair = 500;
    private const int BtcUsdPair = 0;
    private const decimal OracleDecimals = 1_000_000_000_000_000_000m;
    // Hoglet's AMM package (same address on mainnet and testnet).
    private const string SpikeAggregatorAddress =
        "0x3045d27b5fada1e30897a741fb184e48ef0bff3717aea23918ebc1e5c7153083";
    private const long MinUnixMs = -62_135_596_800_000;  // 0001-01-01T00:00:00Z
    private const long MaxUnixMs = 253_402_300_799_999;  // 9999-12-31T23:59:59.999Z
    private static readonly TimeSpan MaxPriceAge = TimeSpan.FromMinutes(5);

    public async Task<decimal?> GetSupraBtcAsync(CancellationToken ct)
    {
        var supraUsd = await GetPriceAsync(SupraUsdPair, ct);
        if (supraUsd is null or <= 0)
            return null;
        // No point asking for the second quote if the first is unusable.
        var btcUsd = await GetPriceAsync(BtcUsdPair, ct);
        if (btcUsd is null or <= 0)
            return null;
        try
        {
            return Math.Round(supraUsd.Value / btcUsd.Value, 18);
        }
        catch (OverflowException ex)
        {
            logger.LogWarning(ex, "Supra oracle prices cannot be divided");
            return null;
        }
    }

    public async Task<decimal?> GetSpikeBtcAsync(CancellationToken ct)
    {
        var spikeUsd = await GetSpikeUsdAsync(ct);
        if (spikeUsd is null or <= 0)
            return null;
        var btcUsd = await GetPriceAsync(BtcUsdPair, ct);
        if (btcUsd is null or <= 0)
            return null;
        try
        {
            return Math.Round(spikeUsd.Value / btcUsd.Value, 24);
        }
        catch (OverflowException ex)
        {
            logger.LogWarning(ex, "Spike price cannot be converted to BTC");
            return null;
        }
    }

    /// <summary>
    /// USD price of Spike from Hoglet's price_aggregator: AMM TWAP blended with the Supra
    /// Oracle SUPRA/USD feed. Returns raw/10^decimals, i.e. USD per whole SPIKE.
    /// </summary>
    private async Task<decimal?> GetSpikeUsdAsync(CancellationToken ct)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                function = $"{SpikeAggregatorAddress}::price_aggregator::get_coin_price_in_usd",
                type_arguments = new[] { SupraAsset.Spike.CoinType },
                arguments = Array.Empty<string>()
            });
            var http = httpClientFactory.CreateClient("supra");
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await http.PostAsync($"{BaseUrl}/rpc/v3/view", content, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Supra RPC spike price request failed with {StatusCode}", response.StatusCode);
                return null;
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (!TryGetProperty(json.RootElement, "result", out var result) ||
                result.ValueKind != JsonValueKind.Array || result.GetArrayLength() < 2)
            {
                logger.LogWarning("Supra RPC spike price response has unexpected shape");
                return null;
            }

            var rawPrice = ReadDecimal(result[0]);
            var decimals = ReadLong(result[1]);
            if (rawPrice is null or <= 0 || decimals is null or < 0 or > 28)
            {
                logger.LogWarning("Spike price is missing or has an unusable scale");
                return null;
            }

            var divisor = 1m;
            for (var i = 0; i < decimals.Value; i++)
                divisor *= 10m;
            return rawPrice.Value / divisor;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Supra RPC spike price request failed");
            return null;
        }
    }


    public async Task<long> GetBlockHeightAsync(CancellationToken ct)
    {
        try
        {
            var http = httpClientFactory.CreateClient("supra");
            using var response = await http.GetAsync($"{BaseUrl}/rpc/v3/block", ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Supra RPC block request failed with {StatusCode}", response.StatusCode);
                return 0;
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (json.RootElement.ValueKind != JsonValueKind.Object)
            {
                logger.LogWarning("Supra RPC block response is not an object");
                return 0;
            }

            if (TryGetProperty(json.RootElement, "header", out var header) &&
                TryGetProperty(header, "height", out var height) &&
                height.ValueKind == JsonValueKind.Number &&
                height.TryGetInt64(out var value))
                return value;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Supra RPC block request failed");
            return 0;
        }

        logger.LogWarning("Supra RPC block response has no header.height");
        return 0;
    }

    public Task<IReadOnlyList<SupraDeposit>> GetDepositsAsync(string address, CancellationToken ct)
        => GetDepositsAsync(address, SupraAsset.Supra, ct);

    public async Task<IReadOnlyList<SupraDeposit>> GetDepositsAsync(string address, SupraAsset asset, CancellationToken ct)
    {
        try
        {
            var http = httpClientFactory.CreateClient("supra");
            using var response = await http.GetAsync(
                $"{BaseUrl}/rpc/v4/accounts/{address}/coin_transactions?count=20&ascending=false", ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new SupraRateLimitedException();
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Supra RPC coin transactions for {Address} failed with {StatusCode}", address, response.StatusCode);
                return Array.Empty<SupraDeposit>();
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (json.RootElement.ValueKind != JsonValueKind.Array)
            {
                logger.LogWarning("Supra RPC coin transactions response for {Address} is not an array", address);
                return Array.Empty<SupraDeposit>();
            }

            var deposits = new List<SupraDeposit>();
            foreach (var tx in json.RootElement.EnumerateArray())
            {
                if (tx.ValueKind != JsonValueKind.Object ||
                    !TryGetProperty(tx, "status", out var status) ||
                    status.ValueKind != JsonValueKind.String || status.GetString() != "Success" ||
                    !TryGetProperty(tx, "hash", out var hash) ||
                    hash.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(hash.GetString()) ||
                    !TryGetProperty(tx, "block_header", out var blockHeader) ||
                    !TryGetProperty(blockHeader, "height", out var heightElement) ||
                    heightElement.ValueKind != JsonValueKind.Number || !heightElement.TryGetInt64(out var blockHeight) ||
                    !TryGetProperty(tx, "output", out var output) ||
                    !TryGetProperty(output, "Move", out var move) ||
                    !TryGetProperty(move, "events", out var events) ||
                    events.ValueKind != JsonValueKind.Array)
                    continue;

                var eventIndex = 0;
                foreach (var moveEvent in events.EnumerateArray())
                {
                    if (!IsDepositFor(moveEvent, address, asset.CoinType, out var amountElement))
                        continue;
                    // Order among matching deposit events of this transaction; the tx list is immutable.
                    var index = eventIndex++;
                    var rawAmount = ReadDecimal(amountElement);
                    // A CoinDeposit above zero is a transfer; the chain also emits zero-value deposits.
                    if (rawAmount is null or <= 0)
                        continue;
                    deposits.Add(new SupraDeposit(hash.GetString()!, blockHeight,
                        rawAmount.Value / asset.UnitsPerCoin, index));
                }
            }

            return deposits;
        }
        catch (SupraRateLimitedException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Supra RPC coin transactions for {Address} failed", address);
            return Array.Empty<SupraDeposit>();
        }
    }

    public async Task<string?> GetFeatureFlagsAsync(CancellationToken ct)
    {
        try
        {
            var http = httpClientFactory.CreateClient("supra");
            using var response = await http.GetAsync($"{BaseUrl}/rpc/v3/accounts/0x1/resources/0x1::features::Features", ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Supra RPC feature flags request failed with {StatusCode}", response.StatusCode);
                return null;
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (TryGetProperty(json.RootElement, "data", out var data) &&
                TryGetProperty(data, "features", out var features) &&
                features.ValueKind == JsonValueKind.String)
                return features.GetString();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Supra RPC feature flags request failed");
            return null;
        }

        logger.LogWarning("Supra RPC feature flags response has no data.features");
        return null;
    }

    private static bool IsDepositFor(JsonElement moveEvent, string address, string coinType, out JsonElement amount)
    {
        amount = default;
        if (moveEvent.ValueKind != JsonValueKind.Object ||
            !TryGetProperty(moveEvent, "type", out var type) ||
            type.ValueKind != JsonValueKind.String || type.GetString() != "0x1::coin::CoinDeposit" ||
            !TryGetProperty(moveEvent, "data", out var data) ||
            !TryGetProperty(data, "account", out var account) ||
            account.ValueKind != JsonValueKind.String ||
            !string.Equals(account.GetString(), address, StringComparison.OrdinalIgnoreCase) ||
            !TryGetProperty(data, "coin_type", out var coinTypeElement) ||
            coinTypeElement.ValueKind != JsonValueKind.String || coinTypeElement.GetString() != coinType ||
            !TryGetProperty(data, "amount", out var amountValue))
            return false;
        amount = amountValue;
        return true;
    }

    private async Task<decimal?> GetPriceAsync(int pair, CancellationToken ct)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                function = $"{options.OracleModule}::get_price",
                type_arguments = Array.Empty<int>(),
                arguments = new[] { pair }
            });
            var http = httpClientFactory.CreateClient("supra");
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await http.PostAsync($"{BaseUrl}/rpc/v3/view", content, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Supra RPC price request for pair {Pair} failed with {StatusCode}", pair, response.StatusCode);
                return null;
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (!TryGetProperty(json.RootElement, "result", out var result) ||
                result.ValueKind != JsonValueKind.Array || result.GetArrayLength() < 3)
            {
                logger.LogWarning("Supra RPC price response for pair {Pair} has unexpected shape", pair);
                return null;
            }

            var rawPrice = ReadDecimal(result[0]);
            var timestampMs = ReadLong(result[2]);
            var now = DateTimeOffset.UtcNow;
            // A timestamp far ahead of us (broken clock or bogus answer) is as invalid as a stale one.
            var priceTime = timestampMs is >= MinUnixMs and <= MaxUnixMs
                ? DateTimeOffset.FromUnixTimeMilliseconds(timestampMs.Value)
                : (DateTimeOffset?)null;
            if (rawPrice is null or <= 0 || priceTime is null ||
                (now - priceTime.Value).Duration() > MaxPriceAge)
            {
                logger.LogWarning("Supra oracle price for pair {Pair} is missing or stale", pair);
                return null;
            }

            return rawPrice / OracleDecimals;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Supra RPC price request for pair {Pair} failed", pair);
            return null;
        }
    }

    private string BaseUrl => options.RpcUrl.TrimEnd('/');

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value);
    }

    private static decimal? ReadDecimal(JsonElement element)
        => element.ValueKind switch
        {
            JsonValueKind.String when decimal.TryParse(element.GetString(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var value) => value,
            JsonValueKind.Number when element.TryGetDecimal(out var value) => value,
            _ => null
        };

    private static long? ReadLong(JsonElement element)
        => element.ValueKind switch
        {
            JsonValueKind.String when long.TryParse(element.GetString(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var value) => value,
            JsonValueKind.Number when element.TryGetInt64(out var value) => value,
            _ => null
        };
}
