using System.Text.Json;
using Dashboard.Core.Models;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>S2.8: VRAM total, loaded models and slot count are not on /metrics at all, so this
/// is a second, much slower poll loop against /v1/status and /props -- not the metrics loop.
/// Cached for <see cref="CacheLifetime"/> because both endpoints change on the scale of minutes,
/// not seconds, and a second fast poll against the same engine is a good way to make a healthy
/// engine look busy (S2 doc, section 12). A failed fetch clears the cache so the next call
/// retries rather than serving a stale success forever.</summary>
internal sealed class StrataStatusCache
{
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(30);

    private readonly string _statusUrl;
    private readonly string _propsUrl;
    private readonly IHttpClientFactory _httpFactory;

    private (IReadOnlyList<string>? LoadedModels, long? TotalVramBytes, int? CatalogCount)? _cached;
    private DateTime _cachedAt;

    public StrataStatusCache(string metricsUrl, IHttpClientFactory httpFactory)
    {
        var baseUrl = metricsUrl.Trim().TrimEnd('/');
        if (baseUrl.EndsWith("/metrics", StringComparison.OrdinalIgnoreCase))
            baseUrl = baseUrl[..^"/metrics".Length];
        _statusUrl = baseUrl + "/v1/status";
        _propsUrl = baseUrl + "/props";
        _httpFactory = httpFactory;
    }

    public async Task<(IReadOnlyList<string>? LoadedModels, long? TotalVramBytes, int? CatalogCount)> GetAsync(CancellationToken ct = default)
    {
        if (_cached is { } cached && DateTime.UtcNow - _cachedAt < CacheLifetime)
            return cached;

        using var client = _httpFactory.CreateClient("metrics");
        IReadOnlyList<string>? loadedModels = null;
        long? totalVramBytes = null;
        int? catalogCount = null;

        try
        {
            using var status = JsonDocument.Parse(await client.GetStringAsync(_statusUrl, ct));
            var root = status.RootElement;

            // Never machine.hardware_static.gpu_vram_total_mib: that is a config declaration,
            // not a measurement, and does not track the live total (S2.8 ground rule).
            if (root.TryGetProperty("machine", out var machine) &&
                machine.TryGetProperty("gpu", out var gpu) &&
                gpu.TryGetProperty("total_mib", out var totalMib))
            {
                totalVramBytes = (long)(totalMib.GetDouble() * 1024 * 1024);
            }

            var loaded = root.TryGetProperty("loaded", out var loadedEl) && loadedEl.GetBoolean();
            var model = root.TryGetProperty("model", out var modelEl) ? modelEl.GetString() : null;
            loadedModels = loaded && !string.IsNullOrEmpty(model) ? [model] : [];
        }
        catch
        {
            // /v1/status unreachable: leave these null rather than guess.
        }

        try
        {
            using var props = JsonDocument.Parse(await client.GetStringAsync(_propsUrl, ct));
            if (props.RootElement.TryGetProperty("total_slots", out var slots))
                catalogCount = slots.GetInt32();
        }
        catch
        {
            // /props unreachable: leave catalogCount null rather than guess.
        }

        var result = (loadedModels, totalVramBytes, catalogCount);
        if (loadedModels is not null || totalVramBytes is not null || catalogCount is not null)
        {
            _cached = result;
            _cachedAt = DateTime.UtcNow;
        }
        else
        {
            _cached = null; // both calls failed: don't cache a wholly empty result, retry next poll
        }

        return result;
    }
}
