using Dashboard.Core.Models;

namespace Dashboard.Web.Metrics;

/// <summary>Time-to-first-token p95, estimated by PrometheusParser from the engine's own
/// time_to_first_token_seconds histogram buckets -- vLLM, Strata and Xenithium report it
/// (EngineCapability.TtftPercentile); llama.cpp never reaches that parser, so it stays
/// unavailable there instead of showing a number derived a different way.</summary>
public sealed class TtftPercentileWidgetSource : IMetricsWidgetSource
{
    public int SortOrder => 20;

    public MetricsWidgetDefinition Definition { get; } = new(
        Key: "ttft-p95",
        Capability: EngineCapability.TtftPercentile,
        StatLabel: "TTFT p95",
        ChartTitle: "Time to first token, p95 (ms)",
        Unit: "ms",
        UnavailableMessage: "This engine doesn't report a time-to-first-token histogram.",
        SparkCanvasId: "ov2-ttft-p95-spark",
        SparkSeries: [new("ttft-p95", "TTFT p95", "var(--ui-chart-3)", s => s.TtftP95Sec * 1000.0)],
        SparkOptions: new Dictionary<string, object> { ["yMin"] = 0.0 },
        FullCanvasId: "ov2-ttft-p95",
        FullSeries: [new("ttft-p95", "TTFT p95", "var(--ui-chart-3)", s => s.TtftP95Sec * 1000.0)],
        FullOptions: new Dictionary<string, object> { ["yMin"] = 0.0 });
}
