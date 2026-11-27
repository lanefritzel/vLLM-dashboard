namespace Dashboard.Web.Metrics;

/// <summary>Generation/prompt throughput -- every engine reports this, so it has no capability
/// requirement (always available).</summary>
public sealed class ThroughputWidgetSource : IMetricsWidgetSource
{
    public int SortOrder => 0;

    public MetricsWidgetDefinition Definition { get; } = new(
        Key: "throughput",
        Capability: null,
        StatLabel: "Throughput",
        ChartTitle: "Throughput (tok/s)",
        Unit: "tok/s live",
        UnavailableMessage: "",
        SparkCanvasId: "ov2-throughput-spark",
        SparkSeries: [new("gen", "generation", "var(--ui-chart-2)", s => s.GenTps)],
        SparkOptions: null,
        FullCanvasId: "ov2-throughput",
        FullSeries:
        [
            new("gen", "generation", "var(--ui-chart-2)", s => s.GenTps, Fill: true),
            new("prompt", "prompt", "var(--ui-chart-1)", s => s.PromptTps),
        ],
        FullOptions: null);
}
