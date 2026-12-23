using Dashboard.Core.Models;

namespace Dashboard.Web.Metrics;

/// <summary>Tokens landed per decode step, read straight off Xenithium's SSE tick stream -- the
/// live companion to SpecDecodeWidgetSource's cumulative draft-acceptance ratio, and to
/// DecodeStepWidgetSource's step timing (same tick, same EngineCapability.DecodeStepPercentile
/// gate: no other engine's tick/metrics stream reports this).</summary>
public sealed class TokensPerStepWidgetSource : IMetricsWidgetSource
{
    public int SortOrder => 31;

    public MetricsWidgetDefinition Definition { get; } = new(
        Key: "tokens-per-step",
        Capability: EngineCapability.DecodeStepPercentile,
        StatLabel: "Tokens/step",
        ChartTitle: "Tokens landed per decode step",
        Unit: "tok/step",
        UnavailableMessage: "This engine doesn't report tokens landed per decode step.",
        SparkCanvasId: "ov2-tokens-per-step-spark",
        SparkSeries: [new("tps", "tokens/step", "var(--ui-chart-2)", s => s.TokensPerStep)],
        SparkOptions: new Dictionary<string, object> { ["yMin"] = 0.0 },
        FullCanvasId: "ov2-tokens-per-step",
        FullSeries: [new("tps", "tokens/step", "var(--ui-chart-2)", s => s.TokensPerStep, Fill: true)],
        FullOptions: new Dictionary<string, object> { ["yMin"] = 0.0 });
}
