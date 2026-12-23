using Dashboard.Core.Abstractions;
using Dashboard.Core.Models;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>Scrapes Xenithium's <c>/metrics</c> exactly like <see cref="VllmPrometheusSource"/>
/// (same vllm:-prefixed names, Xenithium Integration doc section 4.2/12.4), then merges in the
/// values <c>/metrics</c> doesn't carry: live tok/s, decode-step timing and tokens_per_step, all
/// read off <see cref="IXenithiumLiveTickCache"/> (fed by a separate, long-lived SSE reader --
/// section 4.6). Same "merge a separately-fetched value onto an otherwise-normal snapshot" shape
/// as <see cref="StrataPrometheusSource"/>'s own status/VRAM merge.</summary>
public sealed class XenithiumPrometheusSource : IMetricsSource
{
    private readonly VllmPrometheusSource _inner;
    private readonly IXenithiumLiveTickCache _liveTicks;
    private readonly string _sourceId;

    public XenithiumPrometheusSource(string metricsUrl, string sourceId, IHttpClientFactory httpFactory, IXenithiumLiveTickCache liveTicks)
    {
        _inner = new VllmPrometheusSource(metricsUrl, httpFactory);
        _liveTicks = liveTicks;
        _sourceId = sourceId;
    }

    public SourceType Type => SourceType.Xenithium;

    public async Task<MetricsSnapshot> ScrapeAsync(CancellationToken ct = default)
    {
        var snapshot = await _inner.ScrapeAsync(ct);
        if (!snapshot.Up)
            return snapshot;

        var now = DateTime.UtcNow;
        var liveTokS = _liveTicks.TryGet(_sourceId, now);
        if (liveTokS is not null)
            snapshot = snapshot with { LiveTokensPerSec = liveTokS };

        var decodeStep = _liveTicks.TryGetDecodeStep(_sourceId, now);
        if (decodeStep is not null)
            snapshot = snapshot with
            {
                DecodeStepP50Ms = decodeStep.Value.P50Ms,
                DecodeStepP95Ms = decodeStep.Value.P95Ms,
                DecodeFloorMs = decodeStep.Value.FloorMs,
            };

        var tokensPerStep = _liveTicks.TryGetTokensPerStep(_sourceId, now);
        if (tokensPerStep is not null)
            snapshot = snapshot with { TokensPerStep = tokensPerStep };

        return snapshot;
    }

    public Task<bool> HealthAsync(CancellationToken ct = default) => _inner.HealthAsync(ct);
}
