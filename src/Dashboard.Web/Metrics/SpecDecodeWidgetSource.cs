using Dashboard.Core.Models;

namespace Dashboard.Web.Metrics;

/// <summary>Draft-acceptance ratio for speculative decoding -- how many drafted tokens the
/// target model actually accepts, derived from vLLM's own vllm:spec_decode_* /metrics counters
/// (EngineCapability.SpecDecode: vLLM and Xenithium). Unavailable for an engine that doesn't run
/// or doesn't report speculative decoding, rather than showing a ratio of two counters that are
/// always zero.</summary>
public sealed class SpecDecodeWidgetSource : IMetricsWidgetSource
{
    public int SortOrder => 40;

    private static double? AcceptancePct(MetricsSample s) => s.DraftAcceptanceRatio * 100.0;

    public MetricsWidgetDefinition Definition { get; } = new(
        Key: "spec-decode",
        Capability: EngineCapability.SpecDecode,
        StatLabel: "Draft acceptance",
        ChartTitle: "Speculative decoding: draft acceptance (%)",
        Unit: "%",
        UnavailableMessage: "This engine doesn't run or report speculative decoding.",
        SparkCanvasId: "ov2-spec-decode-spark",
        SparkSeries: [new("accept", "draft acceptance %", "var(--ui-chart-1)", AcceptancePct)],
        SparkOptions: new Dictionary<string, object> { ["yMin"] = 0.0, ["yMax"] = 100.0 },
        FullCanvasId: "ov2-spec-decode",
        FullSeries: [new("accept", "draft acceptance %", "var(--ui-chart-1)", AcceptancePct, Fill: true)],
        FullOptions: new Dictionary<string, object> { ["yMin"] = 0.0, ["yMax"] = 100.0 });
}
