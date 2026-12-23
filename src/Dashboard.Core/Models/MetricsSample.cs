namespace Dashboard.Core.Models;

/// <summary>
/// One aggregated sample: gauge values at <see cref="Ts"/> plus rates/averages
/// computed against the previous snapshot. This is what the ring buffer stores
/// and what is broadcast to the UI and persisted.
/// </summary>
public sealed record MetricsSample
{
    public DateTime Ts { get; init; }
    public string SourceId { get; init; } = "";
    public string SourceLabel { get; init; } = "";
    public string? ModelName { get; init; }

    public int Running { get; init; }
    public int Waiting { get; init; }
    public double? KvPct { get; init; }

    public double? GenTps { get; init; }
    public double? PromptTps { get; init; }
    public double? ReqTps { get; init; }

    public double? TtftAvgSec { get; init; }
    // Estimated straight from the engine's own cumulative histogram buckets (linear
    // interpolation within the matching bucket), not rate-derived like TtftAvgSec above --
    // it's already a distribution estimate over the whole run, so the aggregator just passes
    // it through. Null for an engine whose /metrics has no time_to_first_token_seconds_bucket
    // series (llama.cpp never reaches this parser at all; see PrometheusParser.TtftBucketMetric).
    public double? TtftP95Sec { get; init; }
    public double? ItlAvgSec { get; init; }
    public double? E2eAvgSec { get; init; }
    public double? QueueAvgSec { get; init; }

    public double? PrefixHitRatio { get; init; }
    public long? PreemptionsTotal { get; init; }
    // Speculative decoding: how many drafted tokens actually land, as a 0-1 ratio over the
    // interval (same rate-over-counter-delta shape as PrefixHitRatio). Null for an engine that
    // doesn't run or doesn't report speculative decoding (see EngineCapability.SpecDecode).
    public double? DraftAcceptanceRatio { get; init; }

    public bool Up { get; init; }
    public string? Error { get; init; }

    // Ollama-only fields.
    public IReadOnlyList<string>? LoadedModels { get; init; }
    public long? TotalVramBytes { get; init; }
    public int? CatalogCount { get; init; }

    // Live/instantaneous values straight from the snapshot -- not rate-computed by the
    // aggregator, since an engine that reports these already measured them in real time.
    // Null for an engine that doesn't report one (today: everything but Strata).
    public double? LiveTokensPerSec { get; init; }
    public string? LiveState { get; init; }

    // Xenithium-only decode-step timing, straight from the snapshot like LiveTokensPerSec
    // above -- already an instantaneous reading off the SSE tick stream, not something the
    // aggregator rate-computes. Null for every other engine.
    public double? DecodeStepP50Ms { get; init; }
    public double? DecodeStepP95Ms { get; init; }
    public double? DecodeFloorMs { get; init; }
    public double? TokensPerStep { get; init; }
}
