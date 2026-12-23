using Dashboard.Core.Abstractions;
using Dashboard.Core.Models;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>Builds the right source implementation for a given source config.</summary>
public sealed class MetricsSourceFactory : IMetricsSourceFactory
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly IXenithiumLiveTickCache _xenithiumLiveTicks;

    public MetricsSourceFactory(IHttpClientFactory httpFactory, IXenithiumLiveTickCache xenithiumLiveTicks)
    {
        _httpFactory = httpFactory;
        _xenithiumLiveTicks = xenithiumLiveTicks;
    }

    public IMetricsSource Create(SourceInfo source)
    {
        return source.Type switch
        {
            SourceType.Ollama => new OllamaSource(source.InferenceUrl, _httpFactory),
            SourceType.Mock => new MockMetricsSource(),
            SourceType.LlamaCpp => new LlamaCppMetricsSource(source.InferenceUrl, _httpFactory),
            SourceType.Strata => new StrataPrometheusSource(source.MetricsUrl, _httpFactory),
            // Xenithium Integration doc, section 12.4: /metrics emits the same vllm:-prefixed
            // names this parser already maps (section 4.2); live tok/s (absent from /metrics,
            // section 6.4) is merged in from the SSE-fed cache instead (section 4.6).
            SourceType.Xenithium => new XenithiumPrometheusSource(source.MetricsUrl, source.Id, _httpFactory, _xenithiumLiveTicks),
            _ => new VllmPrometheusSource(source.MetricsUrl, _httpFactory),
        };
    }
}
