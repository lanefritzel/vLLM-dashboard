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

    public StrataPrometheusSource(string metricsUrl, IHttpClientFactory httpFactory)
    {
        _inner = new PrometheusTextSource(metricsUrl, httpFactory,
            acceptHeader: "text/plain; version=0.0.4",
            emptyBodyError: "No Strata metrics parsed - the metrics endpoint did not answer in the Prometheus text format.");
    }

    public SourceType Type => SourceType.Strata;

    public Task<MetricsSnapshot> ScrapeAsync(CancellationToken ct = default) => _inner.ScrapeAsync(ct);

    public Task<bool> HealthAsync(CancellationToken ct = default) => _inner.HealthAsync(ct);
}
