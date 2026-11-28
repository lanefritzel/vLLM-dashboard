using Bunit;
using Dashboard.Core.Models;
using Dashboard.Web.Components.UI;
using Dashboard.Web.Metrics;

namespace Dashboard.Web.Tests;

/// <summary>W2 (Widgets &amp; Capability Model Refactor): a widget renders normally when its engine
/// has the capability it needs, and says so plainly -- never a blank or broken tile -- when it
/// doesn't.</summary>
public class MetricsWidgetHostTests : BunitContext
{
    private static readonly MetricsWidgetDefinition KvWidget = new(
        Key: "kv-cache",
        Capability: EngineCapability.KvCacheUsage,
        StatLabel: "KV cache",
        ChartTitle: "KV cache usage (%)",
        Unit: "%",
        UnavailableMessage: "This engine doesn't report KV cache usage.",
        SparkCanvasId: "spark-id",
        SparkSeries: [new("kv", "kv cache %", "red", s => s.KvPct)],
        SparkOptions: null,
        FullCanvasId: "full-id",
        FullSeries: [new("kv", "kv cache %", "red", s => s.KvPct)],
        FullOptions: null);

    private static readonly MetricsWidgetDefinition AlwaysOnWidget = KvWidget with { Capability = null };

    [Fact]
    public void Compact_WhenCapabilityPresent_RendersValueAndSparkCanvas()
    {
        var sample = new MetricsSample { KvPct = 42 };
        var cut = Render<MetricsWidgetHost>(p => p
            .Add(c => c.Definition, KvWidget)
            .Add(c => c.Engine, SourceType.Vllm)
            .Add(c => c.Sample, sample));

        Assert.Contains("42", cut.Markup);
        Assert.Contains("id=\"spark-id\"", cut.Markup);
        Assert.DoesNotContain("doesn't report", cut.Markup);
    }

    [Fact]
    public void Compact_WhenCapabilityMissing_RendersUnavailableMessage_NoCanvas()
    {
        var cut = Render<MetricsWidgetHost>(p => p
            .Add(c => c.Definition, KvWidget)
            .Add(c => c.Engine, SourceType.Ollama)
            .Add(c => c.Sample, new MetricsSample { KvPct = 42 }));

        Assert.Contains("n/a", cut.Markup);
        Assert.Contains("doesn't report KV cache usage", cut.Markup);
        Assert.DoesNotContain("id=\"spark-id\"", cut.Markup);
    }

    [Fact]
    public void Expanded_WhenCapabilityPresent_RendersChartCardAndFullCanvas()
    {
        var cut = Render<MetricsWidgetHost>(p => p
            .Add(c => c.Definition, KvWidget)
            .Add(c => c.Engine, SourceType.Vllm)
            .Add(c => c.Mode, MetricsWidgetMode.Expanded));

        Assert.Contains("KV cache usage (%)", cut.Markup);
        Assert.Contains("id=\"full-id\"", cut.Markup);
    }

    [Fact]
    public void Expanded_WhenCapabilityMissing_RendersNothing()
    {
        var cut = Render<MetricsWidgetHost>(p => p
            .Add(c => c.Definition, KvWidget)
            .Add(c => c.Engine, SourceType.Ollama)
            .Add(c => c.Mode, MetricsWidgetMode.Expanded));

        Assert.Equal("", cut.Markup.Trim());
    }

    [Fact]
    public void NullCapability_IsAlwaysAvailable_RegardlessOfEngine()
    {
        var cut = Render<MetricsWidgetHost>(p => p
            .Add(c => c.Definition, AlwaysOnWidget)
            .Add(c => c.Engine, SourceType.Ollama)
            .Add(c => c.Sample, new MetricsSample { KvPct = 7 }));

        Assert.Contains("id=\"spark-id\"", cut.Markup);
    }
}
