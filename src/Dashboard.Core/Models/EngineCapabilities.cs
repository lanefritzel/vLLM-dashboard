using Dashboard.Core.Recipes;

namespace Dashboard.Core.Models;

/// <summary>What each inference engine can report or support, so the UI can say "not available"
/// rather than render a misleading blank/zero. Values are confirmed against real engines
/// (Findings docs): llama.cpp's /metrics has no KV-cache usage gauge, but P7 gets it a
/// different way (deriving it from each streamed chunk's own <c>timings</c> object via
/// <c>timings_per_token</c> -- see <see cref="LlamaCppChunkTimings"/>), so it reports here
/// too; its startup still has no warm-up phase; the activation-map plugin hooks vLLM's plugin
/// entry point and exists only there.</summary>
public static class EngineCapabilities
{
    /// <summary>A data entry per engine, not a new static method per capability -- adding a
    /// capability or an engine means editing <see cref="_capabilities"/>, nothing else (Widgets
    /// &amp; Capability Model Refactor, W1).</summary>
    private static readonly Dictionary<SourceType, HashSet<EngineCapability>> _capabilities = new()
    {
        [SourceType.Vllm] = new()
        {
            EngineCapability.KvCacheUsage,
            EngineCapability.ActivationMap,
            EngineCapability.WarmupPhase,
            EngineCapability.TuningDials,
            EngineCapability.TtftPercentile,
            // vllm:spec_decode_* counters are a standard vLLM Prometheus metric family (its own
            // speculative-decoding feature), independent of this particular integration.
            EngineCapability.SpecDecode,
        },
        [SourceType.LlamaCpp] = new() { EngineCapability.KvCacheUsage },
        // S1.8's written TuningDials answer: empty, not a missing entry. The dials Strata has
        // today (S1.4) are runtime config keys, not the sizing-and-memory fields this flag
        // gates -- true would mean "render the vLLM sizing block," which would be wrong for
        // Strata until a dedicated dial editor exists.
        // SpecDecode true: the real Strata capture fixture (tests/fixtures/strata/
        // metrics_prometheus.txt) carries non-zero vllm:spec_decode_num_draft_tokens_total
        // (6135) and vllm:spec_decode_num_accepted_tokens_total (4061) -- MTP speculative
        // decoding genuinely running and reported, not a guess from the metric name alone.
        [SourceType.Strata] = new()
        {
            EngineCapability.StrataRequestContextUsage,
            EngineCapability.TtftPercentile,
            EngineCapability.SpecDecode,
        },
        // Xenithium Integration doc, section 12.2: KvCacheUsage true (honest shared-pool gauge,
        // vllm:kv_cache_usage_perc on /metrics means the same thing here as for vLLM/llama.cpp);
        // WarmupPhase true (the console's own log/plan has one -- section 4.10/Appendix B).
        // TuningDials/ActivationMap false: no vLLM-style sizing block or activation-map plugin.
        // TtftPercentile true: /metrics emits the same time_to_first_token_seconds_bucket
        // series as vLLM (section 4.2), which PrometheusParser already estimates p95 from.
        // DecodeStepPercentile true: its own SSE tick stream (section 4.6) carries step_ms
        // p50/p95 and decode_floor_ms directly -- no other engine's tick/metrics stream has
        // an equivalent reading, so this stays Xenithium-only.
        // SpecDecode true: Xenithium supports speculative decoding natively (MTP/DFlash/
        // lookup, section 1) and its /metrics carries the same vllm:spec_decode_* counters,
        // confirmed live (section 4.2: "mtp, depth 2, position 1 drafted 110,781 accepted
        // 86,678").
        // PerStreamTable true: its own SSE tick stream carries a slots[] array (section 4.6,
        // a real busy-tick capture) -- one row per active generation stream, with per-stream
        // tok/s, context used, tokens/step, TTFT and client. No other engine's tick/metrics
        // stream reports anything equivalent, so this stays Xenithium-only.
        [SourceType.Xenithium] = new()
        {
            EngineCapability.KvCacheUsage,
            EngineCapability.WarmupPhase,
            EngineCapability.TtftPercentile,
            EngineCapability.DecodeStepPercentile,
            EngineCapability.SpecDecode,
            EngineCapability.PerStreamTable,
        },
    };

    public static bool Has(SourceType engine, EngineCapability capability) =>
        _capabilities.TryGetValue(engine, out var set) && set.Contains(capability);

    /// <summary>Whether a probe of this engine's saved expert ranking is worth running --
    /// answers which probe to attempt, not what it found. The result of running that probe
    /// (S5.1's <c>StrataExpertHeatProbe</c>, in Dashboard.Infrastructure.Visualizer) belongs
    /// on <see cref="ExpertHeatCapability"/>, never here, because it is a fact about one model
    /// on one instance, not a static engine claim.</summary>
    public static bool CanProbeExpertHeat(SourceType engine) => engine == SourceType.Strata;

    /// <summary>Whether this engine takes the served name and the context length as argv
    /// tokens. Strata takes neither: its name is a config alias and its context length is a
    /// property of the pack, so the recipe editor shows its own dials instead. Xenithium takes
    /// neither either: both are XEN_* config keys (section 9 of the Xenithium Integration doc),
    /// pushed via PUT /api/settings, not argv.</summary>
    public static bool SetsNameAndContextViaArgv(SourceType engine) =>
        engine != SourceType.Strata && engine != SourceType.Xenithium;

    /// <summary>S3.2: whether this engine's instance always points at a process the
    /// dashboard neither started nor controls -- so there is nothing for deploy, stop,
    /// restart or swap to act on, and no supervisor will ever register for it. Strata was
    /// attach-only under S0.3's Shape A decision; S4 flipped it to hosted (one fixed model
    /// per instance still, but the dashboard itself deploys/stops/restarts/swaps it, the same
    /// as vLLM/llama.cpp) -- no engine is attach-only today.</summary>
    public static bool IsAttachOnly(SourceType engine) => false;

    /// <summary>The flag this engine's argv uses for a recipe's served model name. Callers must
    /// gate on <see cref="SetsNameAndContextViaArgv"/> first -- Strata has no such flag.</summary>
    public static string ServedNameFlag(SourceType engine) => engine switch
    {
        SourceType.LlamaCpp => EngineFlags.LlamaCppAlias,
        SourceType.Strata => throw new NotSupportedException(
            "Strata's served name is a config alias, not an argv flag."),
        SourceType.Xenithium => throw new NotSupportedException(
            "Xenithium's served name is the XEN_SERVED_NAME config key, not an argv flag."),
        _ => EngineFlags.VllmServedModelName,
    };

    /// <summary>The flag this engine's argv uses for a recipe's context length. Callers must
    /// gate on <see cref="SetsNameAndContextViaArgv"/> first -- Strata has no such flag.</summary>
    public static string ContextLengthFlag(SourceType engine) => engine switch
    {
        SourceType.LlamaCpp => EngineFlags.LlamaCppCtxSize,
        SourceType.Strata => throw new NotSupportedException(
            "Strata's context length is a property of the pack, not an argv flag."),
        SourceType.Xenithium => throw new NotSupportedException(
            "Xenithium's context length is the XEN_CONTEXT config key, not an argv flag."),
        _ => EngineFlags.VllmMaxModelLen,
    };

    /// <summary>The ONE list of engines a user can choose for an instance. The picker, the label
    /// lookup and save-time validation are all derived from it, so adding an engine means adding a
    /// row here (plus its arg builder, which a test requires) and nothing else. The storage string
    /// comes from <see cref="SourceTypeExtensions.ToStorage"/>, never a second literal.</summary>
    public static IReadOnlyList<EngineOption> Options { get; } =
    [
        new(SourceType.Vllm, SourceType.Vllm.ToStorage(), "vLLM"),
        new(SourceType.LlamaCpp, SourceType.LlamaCpp.ToStorage(), "llama.cpp"),
        new(SourceType.Strata, SourceType.Strata.ToStorage(), "Strata"),
        new(SourceType.Xenithium, SourceType.Xenithium.ToStorage(), "Xenithium"),
    ];

    /// <summary>What a new instance starts as.</summary>
    public static EngineOption DefaultEngine => Options[0];

    /// <summary>User-facing engine name for labels and messages.</summary>
    public static string DisplayName(SourceType engine) =>
        Options.FirstOrDefault(o => o.Type == engine)?.Label ?? engine.ToString();

    /// <summary>True only for the exact storage string of a selectable engine.
    /// <see cref="SourceTypeExtensions.FromStorage"/> quietly maps anything unrecognised to vLLM, so a
    /// save must reject a typo rather than let it become vLLM.</summary>
    public static bool IsKnownEngine(string? value) => Options.Any(o => o.Storage == value);
}

/// <summary>One selectable engine: its type, the string persisted on an instance, and its label.</summary>
public sealed record EngineOption(SourceType Type, string Storage, string Label);

/// <summary>Something an engine either can or can't report/support -- see <see cref="EngineCapabilities"/>.</summary>
public enum EngineCapability
{
    /// <summary>S2.4's decided answer: false for Strata, kept false on purpose rather than left
    /// over from S1. Strata's vllm:kv_cache_usage_perc sample is real (the scraper fills
    /// MetricsSnapshot.KvPct from it honestly) but its own help text defines it as the running
    /// request's share of its context, not vLLM's shared-pool quantity this capability's label
    /// names -- so the card stays "not available" rather than relabel a different measurement
    /// under the old name. Flips to true only together with a tile that names Strata's own
    /// quantity (plan S3.4), never alone.</summary>
    KvCacheUsage,
    /// <summary>Per-layer activity of a dense model, streamed by the vLLM plugin that hooks its
    /// plugin entry point. Not the only per-layer view this dashboard could ever show -- see
    /// Strata's expert heat, which is a different quantity (<see cref="ExpertHeatCapability"/>)
    /// that happens to look similar on screen and is probed separately, not through this flag.</summary>
    ActivationMap,
    /// <summary>Left as-is for Strata in S1 (false, via the empty <c>_capabilities</c> entry) --
    /// S4.7 is the phase that answers this for Strata from measurement, not this phase.</summary>
    WarmupPhase,
    /// <summary>For Strata: deliberately false (S1.8's written answer). Strata's dials today
    /// (S1.4) are runtime config keys, not the sizing-and-memory fields this flag gates --
    /// true would mean "render the vLLM sizing block," which would be wrong until a dedicated
    /// Strata dial editor exists.</summary>
    TuningDials,
    /// <summary>Plan S3.4, the tile <see cref="KvCacheUsage"/>'s own doc comment promised:
    /// Strata-only, reads the exact same MetricsSnapshot.KvPct value as KvCacheUsage would,
    /// but under a label that says what it actually is -- the running request's own share of
    /// its context, never a shared-pool fullness figure vLLM/llama.cpp's label would imply.</summary>
    StrataRequestContextUsage,
    /// <summary>Whether this engine's /metrics carries a time_to_first_token_seconds histogram
    /// with _bucket lines -- PrometheusParser estimates a p95 from those buckets only for
    /// engines that emit them (vLLM, Strata, Xenithium all share the same vllm:-prefixed
    /// dialect). llama.cpp never reaches that parser at all (its own chunk-timings-based
    /// source), so it stays false here rather than reporting a percentile it can't produce.</summary>
    TtftPercentile,
    /// <summary>Whether this engine's own SSE tick stream reports per-decode-step timing
    /// (<c>step_ms.p50</c>/<c>step_ms.p95</c>) alongside the hardware's decode floor
    /// (<c>decode_floor_ms</c>) -- Xenithium-only (section 4.6); no other engine's live stream
    /// or /metrics carries an equivalent per-step reading.</summary>
    DecodeStepPercentile,
    /// <summary>Whether this engine's /metrics carries the vllm:spec_decode_* counters
    /// (num_draft_tokens_total, num_accepted_tokens_total) a draft-acceptance ratio is derived
    /// from -- true for vLLM (the metric family's own origin), Xenithium (confirmed live,
    /// Xenithium Integration doc section 4.2) and Strata (confirmed from a real non-zero
    /// capture fixture -- see EngineCapabilities' own comment on its Strata entry). llama.cpp
    /// never reaches this parser at all, so it stays false.</summary>
    SpecDecode,
    /// <summary>Whether this engine's own SSE tick stream reports a per-active-stream table
    /// (slot, state, context used, per-stream tok/s, tokens/step, TTFT, client) -- Xenithium-
    /// only (section 4.6's slots[] array); no other engine's tick/metrics stream carries an
    /// equivalent per-stream breakdown.</summary>
    PerStreamTable,
}
