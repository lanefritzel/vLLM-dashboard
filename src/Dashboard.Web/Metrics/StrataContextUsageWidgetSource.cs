using Dashboard.Core.Models;

namespace Dashboard.Web.Metrics;

/// <summary>Strata-only (plan S3.4): the same MetricsSnapshot.KvPct value KvCacheWidgetSource
/// reads, but labeled for what Strata's own help text says it actually is -- confirmed live
/// (2026-11-28, MANIFEST.md S0.7.3): "the running request's share of its context", a per-request
/// figure that climbs and resets with each request, never a shared KV-pool fullness percentage
/// the way vLLM/llama.cpp's KvCacheWidgetSource tile means it. Showing it under that tile's
/// label would misstate what the number is; this one exists so the real value still has a home.</summary>
public sealed class StrataContextUsageWidgetSource : IMetricsWidgetSource
{
    public int SortOrder => 11;

    public MetricsWidgetDefinition Definition { get; } = new(
        Key: "strata-context-usage",
        Capability: EngineCapability.StrataRequestContextUsage,
        StatLabel: "Context usage (this request)",
        ChartTitle: "Context usage, this request (%)",
        Unit: "%",
        UnavailableMessage: "This engine doesn't report per-request context usage.",
        SparkCanvasId: "ov2-strata-ctx-spark",
        SparkSeries: [new("ctx", "context used %", "var(--ui-chart-6)", s => s.KvPct)],
        SparkOptions: new Dictionary<string, object> { ["yMin"] = 0.0, ["yMax"] = 100.0 },
        FullCanvasId: "ov2-strata-ctx",
        FullSeries: [new("ctx", "context used %", "var(--ui-chart-6)", s => s.KvPct)],
        FullOptions: new Dictionary<string, object> { ["yMin"] = 0.0, ["yMax"] = 100.0 });
}
