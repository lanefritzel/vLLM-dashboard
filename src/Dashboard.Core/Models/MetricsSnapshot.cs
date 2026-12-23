namespace Dashboard.Core.Models;

/// <summary>
/// Raw parsed values from a single scrape, before rate/aggregation.
/// Counters/histograms carry cumulative values; the aggregator turns them into rates.
/// </summary>
public sealed record MetricsSnapshot
{
    public DateTime Ts { get; init; }
    public bool Up { get; init; }
    public string? Error { get; init; }

    // Gauges (already summed over engines).
    public double? Running { get; init; }
    public double? Waiting { get; init; }
    public double? KvPct { get; init; }

    // Cumulative counters (raw).
    public double? GenTokensTotal { get; init; }
    public double? PromptTokensTotal { get; init; }
    public double? ReqCountTotal { get; init; }
    public double? PreemptionsTotal { get; init; }
    public double? PrefixHitsTotal { get; init; }
    public double? PrefixQueriesTotal { get; init; }
    public double? SpecDraftTokensTotal { get; init; }
    public double? SpecAcceptedTokensTotal { get; init; }

    // Histogram _sum / _count (raw cumulative).
    public double? TtftSum { get; init; }
    public double? TtftCount { get; init; }
    public double? TtftP95Sec { get; init; }
    public double? ItlSum { get; init; }
    public double? ItlCount { get; init; }
    public double? E2eSum { get; init; }
    public double? E2eCount { get; init; }
    public double? QueueSum { get; init; }
    public double? QueueCount { get; init; }

    public string? ModelName { get; init; }

    // Ollama scaffold fields, reused as-is by Strata (S2.8) for its /v1/status and /props
    // reads -- not new fields added for Strata; MetricsSnapshot stays engine-neutral (S2.7).
    public IReadOnlyList<string>? LoadedModels { get; init; }
    public long? TotalVramBytes { get; init; }
    public int? CatalogCount { get; init; }

    // Live/instantaneous values (not derived from a counter delta) -- null for an engine
    // that doesn't report one. See PrometheusParser.TryApply's note on strata:live_tok_s.
    public double? LiveTokensPerSec { get; init; }
    public string? LiveState { get; init; }

    // Xenithium-only decode-step timing, merged in from its SSE tick stream the same way as
    // LiveTokensPerSec above (there is no /metrics gauge for these). Null for every other engine.
    public double? DecodeStepP50Ms { get; init; }
    public double? DecodeStepP95Ms { get; init; }
    public double? DecodeFloorMs { get; init; }
    public double? TokensPerStep { get; init; }
}
