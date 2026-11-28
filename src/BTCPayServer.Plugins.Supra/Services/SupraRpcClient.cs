using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace BTCPayServer.Plugins.Supra.Services;

public class SupraRpcClient(IHttpClientFactory httpClientFactory, SupraRpcOptions options, ILogger<SupraRpcClient> logger)
{
    private const int SupraUsdPair = 500;
    private const int BtcUsdPair = 0;
    private const decimal OracleDecimals = 1_000_000_000_000_000_000m;
    private const long MinUnixMs = -62_135_596_800_000;  // 0001-01-01T00:00:00Z
    private const long MaxUnixMs = 253_402_300_799_999;  // 9999-12-31T23:59:59.999Z
    private static readonly TimeSpan MaxPriceAge = TimeSpan.FromMinutes(5);

    public async Task<decimal?> GetSupraBtcAsync(CancellationToken ct)
    {
        var supraUsd = await GetPriceAsync(SupraUsdPair, ct);
        var btcUsd = await GetPriceAsync(BtcUsdPair, ct);
        if (supraUsd is null or <= 0 || btcUsd is null or <= 0)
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
            if (json.RootElement.TryGetProperty("header", out var header) &&
                header.TryGetProperty("height", out var height) &&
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
            if (!json.RootElement.TryGetProperty("result", out var result) ||
                result.ValueKind != JsonValueKind.Array || result.GetArrayLength() < 3)
            {
                logger.LogWarning("Supra RPC price response for pair {Pair} has unexpected shape", pair);
                return null;
            }

            var rawPrice = ReadDecimal(result[0]);
            var timestampMs = ReadLong(result[2]);
            if (rawPrice is null or <= 0 || timestampMs is null ||
                timestampMs < MinUnixMs || timestampMs > MaxUnixMs ||
                DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(timestampMs.Value) > MaxPriceAge)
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
