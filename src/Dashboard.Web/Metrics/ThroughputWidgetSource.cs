using Dashboard.Core.Models;

namespace Dashboard.Web.Metrics;

/// <summary>Generation/prompt throughput -- every engine reports this, so it has no capability
/// requirement (always available).</summary>
public sealed class ThroughputWidgetSource : IMetricsWidgetSource
{
    public int SortOrder => 0;

    /// <summary>GenTps is a rate the aggregator derives from a token counter delta -- correct
    /// for an engine whose counter advances continuously (vLLM, llama.cpp), but flat zero mid-
    /// generation for one that only advances it at completion (confirmed live for Strata via
    /// strata:generation_tokens_total). LiveTokensPerSec is the engine's own already-measured
    /// instantaneous rate (Strata's strata:live_tok_s); preferring it when present is what makes
    /// this tile track a request actually in flight instead of reading zero until it finishes.
    /// Null for every engine that doesn't report one, so this falls back to GenTps unchanged.</summary>
    private static double? Gen(MetricsSample s) => s.LiveTokensPerSec ?? s.GenTps;

    public MetricsWidgetDefinition Definition { get; } = new(
        Key: "throughput",
        Capability: null,
        StatLabel: "Throughput",
        ChartTitle: "Throughput (tok/s)",
        Unit: "tok/s live",
        UnavailableMessage: "",
        SparkCanvasId: "ov2-throughput-spark",
        SparkSeries: [new("gen", "generation", "var(--ui-chart-2)", Gen)],
        SparkOptions: null,
        FullCanvasId: "ov2-throughput",
        FullSeries:
        [
            new("gen", "generation", "var(--ui-chart-2)", Gen, Fill: true),
            new("prompt", "prompt", "var(--ui-chart-1)", s => s.PromptTps),
        ],
        FullOptions: null);
}
