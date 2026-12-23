using Dashboard.Core.Models;

namespace Dashboard.Web.Metrics;

/// <summary>Decode-step timing vs. the hardware's own decode floor -- read straight off
/// Xenithium's SSE tick stream (EngineCapability.DecodeStepPercentile); no other engine reports
/// an equivalent per-step reading, so it stays unavailable there instead of showing a number
/// derived a different way.</summary>
public sealed class DecodeStepWidgetSource : IMetricsWidgetSource
{
    public int SortOrder => 30;

    public MetricsWidgetDefinition Definition { get; } = new(
        Key: "decode-step",
        Capability: EngineCapability.DecodeStepPercentile,
        StatLabel: "Decode step p95",
        ChartTitle: "Decode step time vs. floor (ms)",
        Unit: "ms",
        UnavailableMessage: "This engine doesn't report per-step decode timing.",
        SparkCanvasId: "ov2-decode-step-spark",
        SparkSeries: [new("decode-p95", "step p95", "var(--ui-chart-4)", s => s.DecodeStepP95Ms)],
        SparkOptions: new Dictionary<string, object> { ["yMin"] = 0.0 },
        FullCanvasId: "ov2-decode-step",
        FullSeries:
        [
            new("decode-p95", "step p95", "var(--ui-chart-4)", s => s.DecodeStepP95Ms),
            new("decode-p50", "step p50", "var(--ui-chart-5)", s => s.DecodeStepP50Ms),
            new("decode-floor", "decode floor", "var(--ui-chart-6)", s => s.DecodeFloorMs),
        ],
        FullOptions: new Dictionary<string, object> { ["yMin"] = 0.0 });
}
