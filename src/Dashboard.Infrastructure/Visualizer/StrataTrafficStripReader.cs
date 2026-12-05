using System.Text.Json;

namespace Dashboard.Infrastructure.Visualizer;

/// <summary>S5.7's reading: per-request hit_rate/pcie_share/ram_blobs/file_blobs/file_mb,
/// totals and conversation-cache residency -- all live today with nothing enabled (the S0
/// capture's conversation_cache.enabled is false and hit_rate/pcie_share read null, which
/// is the honest state of an idle, cache-disabled instance, not a broken reading). Comes
/// from Strata's native JSON metrics dialect (no Accept header -- the opposite of S2.1's
/// Prometheus-dialect request), deliberately kept off the MetricsSnapshot path per S2.7's
/// refusal: this is engine-only detail, read on its own seam.</summary>
public sealed record StrataTrafficStrip(
    double? HitRate, double? PcieShare, int? RamBlobs, int? FileBlobs, double? FileMb,
    long? TotalRequests, long? TotalPromptTokens, long? TotalOutputTokens,
    bool CacheEnabled, int? CacheBudgetMib, int? CacheSlots, int? CacheParked, long? CacheBytes);

public sealed class StrataTrafficStripReader
{
    private readonly string _metricsUrl;
    private readonly IHttpClientFactory _httpFactory;

    public StrataTrafficStripReader(string baseUrl, IHttpClientFactory httpFactory)
    {
        var s = baseUrl.Trim().TrimEnd('/');
        _metricsUrl = s.EndsWith("/metrics", StringComparison.OrdinalIgnoreCase) ? s : s + "/metrics";
        _httpFactory = httpFactory;
    }

    public async Task<StrataTrafficStrip?> ReadAsync(CancellationToken ct = default)
    {
        using var client = _httpFactory.CreateClient("metrics");
        try
        {
            // No Accept header -- Strata's native JSON dialect, the one S2.1 deliberately
            // does not request for the regular metrics scrape.
            var body = await client.GetStringAsync(_metricsUrl, ct);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            double? hitRate = null, pcieShare = null, fileMb = null;
            int? ramBlobs = null, fileBlobs = null;
            if (root.TryGetProperty("requests", out var requests) && requests.ValueKind == JsonValueKind.Array && requests.GetArrayLength() > 0)
            {
                var latest = requests[0];
                hitRate = GetNullableDouble(latest, "hit_rate");
                pcieShare = GetNullableDouble(latest, "pcie_share");
                ramBlobs = GetNullableInt(latest, "ram_blobs");
                fileBlobs = GetNullableInt(latest, "file_blobs");
                fileMb = GetNullableDouble(latest, "file_mb");
            }

            long? totalRequests = null, totalPromptTokens = null, totalOutputTokens = null;
            if (root.TryGetProperty("totals", out var totals))
            {
                totalRequests = GetNullableLong(totals, "requests");
                totalPromptTokens = GetNullableLong(totals, "prompt_tokens");
                totalOutputTokens = GetNullableLong(totals, "output_tokens");
            }

            var cacheEnabled = false;
            int? cacheBudgetMib = null, cacheSlots = null, cacheParked = null;
            long? cacheBytes = null;
            if (root.TryGetProperty("conversation_cache", out var cache))
            {
                cacheEnabled = cache.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True;
                cacheBudgetMib = GetNullableInt(cache, "budget_mib");
                cacheSlots = GetNullableInt(cache, "slots");
                cacheParked = GetNullableInt(cache, "parked");
                cacheBytes = GetNullableLong(cache, "bytes");
            }

            return new StrataTrafficStrip(hitRate, pcieShare, ramBlobs, fileBlobs, fileMb,
                totalRequests, totalPromptTokens, totalOutputTokens,
                cacheEnabled, cacheBudgetMib, cacheSlots, cacheParked, cacheBytes);
        }
        catch
        {
            return null;
        }
    }

    private static double? GetNullableDouble(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static int? GetNullableInt(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    private static long? GetNullableLong(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;
}
