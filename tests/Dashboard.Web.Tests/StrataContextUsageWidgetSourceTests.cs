using Dashboard.Core.Models;
using Dashboard.Web.Metrics;

namespace Dashboard.Web.Tests;

/// <summary>Plan S3.4: proves the Strata-only context-usage tile actually reads the real,
/// already-parsed value (MetricsSample.KvPct, confirmed live to carry Strata's honest
/// vllm:kv_cache_usage_perc sample) and is gated to Strata alone, never doubling up with
/// KvCacheWidgetSource's vLLM/llama.cpp tile.</summary>
public class StrataContextUsageWidgetSourceTests
{
    private static readonly MetricsWidgetDefinition Def = new StrataContextUsageWidgetSource().Definition;

    [Fact]
    public void Headline_ReadsKvPct_TheSameFieldTheParserFillsFromStrata()
    {
        var sample = new MetricsSample { Up = true, KvPct = 12.3 };
        Assert.Equal(12.3, Def.Headline(sample));
    }

    [Fact]
    public void FullSeries_ContextSeries_AlsoReadsKvPct()
    {
        var sample = new MetricsSample { Up = true, KvPct = 64.0 };
        var series = Def.FullSeries.Single(s => s.Key == "ctx");
        Assert.Equal(64.0, series.Select(sample));
    }

    [Theory]
    [InlineData(SourceType.Strata, true)]
    [InlineData(SourceType.Vllm, false)]
    [InlineData(SourceType.LlamaCpp, false)]
    public void IsAvailable_StrataOnly(SourceType engine, bool expected) =>
        Assert.Equal(expected, Def.IsAvailable(engine));

    [Fact]
    public void Label_NamesARequest_NeverAPool()
    {
        // The whole reason this tile exists separately from KvCacheWidgetSource: Strata's
        // vllm:kv_cache_usage_perc sample means "this request's own share of its context",
        // not a shared-pool fullness figure -- the label must say so, not borrow KV cache's.
        Assert.Contains("this request", Def.StatLabel, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("KV cache", Def.StatLabel, StringComparison.OrdinalIgnoreCase);
    }
}
