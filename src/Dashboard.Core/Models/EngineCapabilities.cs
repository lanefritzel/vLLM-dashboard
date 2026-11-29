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
        },
        [SourceType.LlamaCpp] = new() { EngineCapability.KvCacheUsage },
    };

    public static bool Has(SourceType engine, EngineCapability capability) =>
        _capabilities.TryGetValue(engine, out var set) && set.Contains(capability);

    /// <summary>Whether a probe of this engine's saved expert ranking is worth running --
    /// answers which probe to attempt, not what it found. The result of running that probe
    /// (not implemented until plan S5.1) belongs on <see cref="ExpertHeatCapability"/>, never here,
    /// because it is a fact about one model on one instance, not a static engine claim.</summary>
    public static bool CanProbeExpertHeat(SourceType engine) => engine == SourceType.Strata;

    /// <summary>The flag this engine's argv uses for a recipe's served model name.</summary>
    public static string ServedNameFlag(SourceType engine) =>
        engine == SourceType.LlamaCpp ? EngineFlags.LlamaCppAlias : EngineFlags.VllmServedModelName;

    /// <summary>The flag this engine's argv uses for a recipe's context length.</summary>
    public static string ContextLengthFlag(SourceType engine) =>
        engine == SourceType.LlamaCpp ? EngineFlags.LlamaCppCtxSize : EngineFlags.VllmMaxModelLen;

    /// <summary>The ONE list of engines a user can choose for an instance. The picker, the label
    /// lookup and save-time validation are all derived from it, so adding an engine means adding a
    /// row here (plus its arg builder, which a test requires) and nothing else. The storage string
    /// comes from <see cref="SourceTypeExtensions.ToStorage"/>, never a second literal.</summary>
    public static IReadOnlyList<EngineOption> Options { get; } =
    [
        new(SourceType.Vllm, SourceType.Vllm.ToStorage(), "vLLM"),
        new(SourceType.LlamaCpp, SourceType.LlamaCpp.ToStorage(), "llama.cpp"),
        new(SourceType.Strata, SourceType.Strata.ToStorage(), "Strata"),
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
    KvCacheUsage,
    /// <summary>Per-layer activity of a dense model, streamed by the vLLM plugin that hooks its
    /// plugin entry point. Not the only per-layer view this dashboard could ever show -- see
    /// Strata's expert heat, which is a different quantity (<see cref="ExpertHeatCapability"/>)
    /// that happens to look similar on screen and is probed separately, not through this flag.</summary>
    ActivationMap,
    WarmupPhase,
    TuningDials,
}
