using Dashboard.Core.Models;

namespace Dashboard.Web.Metrics;

/// <summary>One series drawn on a chart.js canvas: which <see cref="MetricsSample"/> field feeds
/// it (<see cref="Select"/>) and how it's styled. <see cref="MetricsSample"/> is already the
/// shared, engine-normalized shape, so this needs no per-engine knowledge of its own (Widgets
/// &amp; Capability Model Refactor, W2).</summary>
public sealed record ChartSeries(string Key, string Label, string Color, Func<MetricsSample, double?> Select, bool Fill = false);

/// <summary>What one metrics widget needs to be drawn, twice over: a compact sparkline (always in
/// the DOM alongside its stat tile) and a full chart (only in the DOM once expanded). A null
/// <see cref="Capability"/> means every engine can show it (e.g. throughput); otherwise
/// <see cref="IsAvailable"/> gates both canvases, and <see cref="UnavailableMessage"/> is shown
/// in their place instead of a blank or broken tile.</summary>
public sealed record MetricsWidgetDefinition(
    string Key,
    EngineCapability? Capability,
    string StatLabel,
    string ChartTitle,
    string Unit,
    string UnavailableMessage,
    string SparkCanvasId,
    IReadOnlyList<ChartSeries> SparkSeries,
    IReadOnlyDictionary<string, object>? SparkOptions,
    string FullCanvasId,
    IReadOnlyList<ChartSeries> FullSeries,
    IReadOnlyDictionary<string, object>? FullOptions)
{
    /// <summary>The stat tile's single big number -- the first spark series, since that's the one
    /// value this widget is "about" (e.g. throughput's own generation rate, not the prompt rate
    /// the full chart also plots).</summary>
    public double? Headline(MetricsSample? sample) => sample is null ? null : SparkSeries[0].Select(sample);

    public bool IsAvailable(SourceType engine) => Capability is null || EngineCapabilities.Has(engine, Capability.Value);
}

/// <summary>Which of a widget's two forms <see cref="MetricsWidgetHost"/> should render.</summary>
public enum MetricsWidgetMode
{
    /// <summary>Stat tile + sparkline canvas, always in the DOM.</summary>
    Compact,

    /// <summary>Full ChartCard + canvas, only in the DOM once the user expands the chart.</summary>
    Expanded,
}
