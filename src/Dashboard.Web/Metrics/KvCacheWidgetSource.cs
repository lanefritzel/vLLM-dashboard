using Dashboard.Core.Models;

namespace Dashboard.Web.Metrics;

/// <summary>KV cache usage -- vLLM and llama.cpp report it, no other engine does (see
/// <see cref="EngineCapabilities"/>).</summary>
public sealed class KvCacheWidgetSource : IMetricsWidgetSource
{
    public int SortOrder => 10;

    public MetricsWidgetDefinition Definition { get; } = new(
        Key: "kv-cache",
        Capability: EngineCapability.KvCacheUsage,
        StatLabel: "KV cache",
        ChartTitle: "KV cache usage (%)",
        Unit: "%",
        UnavailableMessage: "This engine doesn't report KV cache usage.",
        SparkCanvasId: "ov2-kv-spark",
        SparkSeries: [new("kv", "kv cache %", "var(--ui-chart-6)", s => s.KvPct)],
        SparkOptions: new Dictionary<string, object> { ["yMin"] = 0.0, ["yMax"] = 100.0 },
        FullCanvasId: "ov2-kv",
        FullSeries: [new("kv", "kv cache %", "var(--ui-chart-6)", s => s.KvPct)],
        FullOptions: new Dictionary<string, object> { ["yMin"] = 0.0, ["yMax"] = 100.0 });
}
