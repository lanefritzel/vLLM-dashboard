using Dashboard.Core.Abstractions;
using Dashboard.Core.Models;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>Scrapes a vLLM /metrics endpoint and parses into a snapshot. Sends no Accept
/// header -- vLLM answers its default dialect either way, and this request is unchanged
/// from before the shared <see cref="PrometheusTextSource"/> body was factored out (S2.1).</summary>
public sealed class VllmPrometheusSource : IMetricsSource
{
    private readonly PrometheusTextSource _inner;

    public VllmPrometheusSource(string metricsUrl, IHttpClientFactory httpFactory)
    {
        _inner = new PrometheusTextSource(metricsUrl, httpFactory,
            acceptHeader: null,
            emptyBodyError: "No vllm metrics parsed (empty or unexpected body).");
    }

    public SourceType Type => SourceType.Vllm;

    public Task<MetricsSnapshot> ScrapeAsync(CancellationToken ct = default) => _inner.ScrapeAsync(ct);

    public Task<bool> HealthAsync(CancellationToken ct = default) => _inner.HealthAsync(ct);
}
