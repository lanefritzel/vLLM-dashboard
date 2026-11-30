using Dashboard.Core.Abstractions;
using Dashboard.Core.Models;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>Scrapes a Strata /metrics endpoint and parses into a snapshot. Strata answers
/// Prometheus text by header or by query (?format=prometheus); the header is chosen
/// because the query form fights NormalizeMetricsUrl, which trims and appends /metrics
/// and would have to learn not to append after a query string (S2.1). Without this
/// header Strata answers its native JSON dialect instead, which the parser silently
/// finds nothing in -- see StrataMetricsSourceTests for that failure pinned as a test.</summary>
public sealed class StrataPrometheusSource : IMetricsSource
{
    private readonly PrometheusTextSource _inner;
    private readonly StrataStatusCache _status;

    public StrataPrometheusSource(string metricsUrl, IHttpClientFactory httpFactory)
    {
        _inner = new PrometheusTextSource(metricsUrl, httpFactory,
            acceptHeader: "text/plain; version=0.0.4",
            emptyBodyError: "No Strata metrics parsed - the metrics endpoint did not answer in the Prometheus text format.");
        _status = new StrataStatusCache(metricsUrl, httpFactory);
    }

    public SourceType Type => SourceType.Strata;

    /// <summary>S2.8: VRAM total, loaded models and slot count come from /v1/status and /props,
    /// polled far less often than /metrics (see <see cref="StrataStatusCache"/>) and merged onto
    /// the same snapshot the metrics body produced. A failed status/props fetch never fails the
    /// metrics scrape -- these three fields just stay null.</summary>
    public async Task<MetricsSnapshot> ScrapeAsync(CancellationToken ct = default)
    {
        var snapshot = await _inner.ScrapeAsync(ct);
        if (!snapshot.Up)
            return snapshot;

        var (loadedModels, totalVramBytes, catalogCount) = await _status.GetAsync(ct);
        return snapshot with
        {
            LoadedModels = loadedModels,
            TotalVramBytes = totalVramBytes,
            CatalogCount = catalogCount,
        };
    }

    public Task<bool> HealthAsync(CancellationToken ct = default) => _inner.HealthAsync(ct);
}
