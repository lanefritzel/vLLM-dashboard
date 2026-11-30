using Dashboard.Infrastructure.Scrapers;

namespace Dashboard.Core.Tests;

/// <summary>S2.3: the field-mapping table from the S2 doc, one test per mapped row, against
/// the same real capture StrataMetricsGoldenFixtureTests uses. Each fact names the field it
/// pins so a regression in one mapping doesn't hide behind an unrelated one failing too.</summary>
public class StrataFieldMappingTests
{
    private static ParsedModelMetrics Model() =>
        PrometheusParser.Parse(StrataFixtures.Read("metrics_prometheus.txt")).PickPrimary()!;

    [Fact]
    public void Running_MapsFromNumRequestsRunning() => Assert.Equal(0.0, Model().Running);

    [Fact]
    public void Waiting_MapsFromNumRequestsWaiting() => Assert.Equal(0.0, Model().Waiting);

    [Fact]
    public void KvPct_MapsFromKvCacheUsagePerc_ScaledToAPercent() =>
        // The sample is 0.0-1.0; the parser multiplies by 100 for every engine (the 2026
        // incident this guards against: KvPct displayed and asserted unscaled).
        Assert.Equal(0.0, Model().KvPct);

    [Fact]
    public void PromptTokensTotal_MapsFromPromptTokensTotal() => Assert.Equal(250165, Model().PromptTokensTotal);

    [Fact]
    public void GenTokensTotal_MapsFromGenerationTokensTotal() => Assert.Equal(7195, Model().GenTokensTotal);

    [Fact]
    public void ReqCountTotal_MapsFromRequestSuccessOrE2eLatencyCount() => Assert.Equal(18, Model().ReqCountTotal);

    [Fact]
    public void TtftSum_MapsFromTimeToFirstTokenSecondsSum() => Assert.Equal(30.219662, Model().TtftSum);

    [Fact]
    public void TtftCount_MapsFromTimeToFirstTokenSecondsCount() => Assert.Equal(18, Model().TtftCount);

    [Fact]
    public void ItlSum_MapsFromInterTokenLatencySecondsSum() => Assert.Equal(106.1585, Model().ItlSum);

    [Fact]
    public void ItlCount_MapsFromInterTokenLatencySecondsCount() => Assert.Equal(7177, Model().ItlCount);

    [Fact]
    public void E2eSum_MapsFromE2eRequestLatencySecondsSum() => Assert.Equal(136.004688, Model().E2eSum);

    [Fact]
    public void E2eCount_MapsFromE2eRequestLatencySecondsCount() => Assert.Equal(18, Model().E2eCount);

    [Fact]
    public void QueueSum_StaysNull_NoSampleForItInThisCapture() => Assert.Null(Model().QueueSum);

    [Fact]
    public void QueueCount_StaysNull_NoSampleForItInThisCapture() => Assert.Null(Model().QueueCount);

    [Fact]
    public void PrefixHitsTotal_MapsFromPrefixCacheHitsTotal() => Assert.Equal(211108, Model().PrefixHitsTotal);

    [Fact]
    public void PrefixQueriesTotal_MapsFromPrefixCacheQueriesTotal() => Assert.Equal(250165, Model().PrefixQueriesTotal);

    [Fact]
    public void PreemptionsTotal_MapsFromNumPreemptionsTotal_AnExplainedZero() =>
        // Mapped here (S2.3); what the zero means and whether it is ever surfaced is S2.5.
        Assert.Equal(0.0, Model().PreemptionsTotal);
}
