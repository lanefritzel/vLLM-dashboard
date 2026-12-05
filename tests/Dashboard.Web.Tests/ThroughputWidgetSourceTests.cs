using Dashboard.Core.Models;
using Dashboard.Web.Metrics;

namespace Dashboard.Web.Tests;

/// <summary>The "generation" series (both spark and full) must prefer LiveTokensPerSec over the
/// counter-derived GenTps when an engine reports one -- GenTps is flat zero mid-generation for
/// an engine whose token counter only advances at completion (confirmed live for Strata). See
/// ThroughputWidgetSource.Gen's own note.</summary>
public class ThroughputWidgetSourceTests
{
    private static readonly MetricsWidgetDefinition Def = new ThroughputWidgetSource().Definition;

    [Fact]
    public void Headline_PrefersLiveTokensPerSec_OverGenTps_WhenBothPresent()
    {
        var sample = new MetricsSample { Up = true, GenTps = 5.0, LiveTokensPerSec = 47.6 };
        Assert.Equal(47.6, Def.Headline(sample));
    }

    [Fact]
    public void Headline_FallsBackToGenTps_WhenLiveTokensPerSecIsNull()
    {
        var sample = new MetricsSample { Up = true, GenTps = 110.0, LiveTokensPerSec = null };
        Assert.Equal(110.0, Def.Headline(sample));
    }

    [Fact]
    public void FullSeries_GenerationSeries_AlsoPrefersLiveTokensPerSec()
    {
        var sample = new MetricsSample { Up = true, GenTps = 5.0, LiveTokensPerSec = 47.6 };
        var genSeries = Def.FullSeries.Single(s => s.Key == "gen");
        Assert.Equal(47.6, genSeries.Select(sample));
    }

    [Fact]
    public void FullSeries_PromptSeries_IsUnaffected_NoLiveEquivalentYet()
    {
        var sample = new MetricsSample { Up = true, PromptTps = 12.0 };
        var promptSeries = Def.FullSeries.Single(s => s.Key == "prompt");
        Assert.Equal(12.0, promptSeries.Select(sample));
    }
}
