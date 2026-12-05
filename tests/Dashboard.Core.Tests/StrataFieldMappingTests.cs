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

    // S2.7 revisited: strata:live_tok_s/live_state are a true live rate/state, distinct
    // from the counter-based fields above -- see PrometheusParser.TryApply's note.

    [Fact]
    public void LiveTokensPerSec_MapsFromStrataLiveTokS() => Assert.Equal(0.0, Model().LiveTokensPerSec);

    [Fact]
    public void LiveState_MapsFromStrataLiveState_WhicheverLabelReads1() => Assert.Equal("idle", Model().LiveState);
}

/// <summary>strata:live_state emits one line per possible state with exactly one reading 1
/// (see the golden fixture's "idle" capture, pinned above) -- this is the categorical case
/// StrataFieldMappingTests' fixture doesn't exercise: a request actually in flight.</summary>
public class StrataLiveStateMappingTests
{
    private static string Line(string state, string oneState) =>
        "strata:live_state{model_name=\"m\",state=\"" + state + "\"} " + (state == oneState ? "1" : "0");

    private static string Body(string oneState) => string.Join('\n', new[]
    {
        "# HELP strata:live_state 1 for what the engine is doing (live.state).",
        "# TYPE strata:live_state gauge",
        Line("unloaded", oneState),
        Line("idle", oneState),
        Line("reading", oneState),
        Line("generating", oneState),
        "strata:live_tok_s{model_name=\"m\"} 0",
    });

    [Theory]
    [InlineData("unloaded")]
    [InlineData("idle")]
    [InlineData("reading")]
    [InlineData("generating")]
    public void PicksWhicheverStateLabelReads1(string oneState)
    {
        var model = PrometheusParser.Parse(Body(oneState)).PickPrimary();
        Assert.NotNull(model);
        Assert.Equal(oneState, model!.LiveState);
    }

    [Fact]
    public void Absent_WhenTheEngineDoesNotEmitTheGaugeAtAll()
    {
        var model = PrometheusParser.Parse(
            "vllm:num_requests_running{model_name=\"m\"} 0\n").PickPrimary();
        Assert.NotNull(model);
        Assert.Null(model!.LiveState);
    }
}

/// <summary>S2.5: Strata emits vllm:num_preemptions_total -- the sample is not absent -- and
/// its own help text says it does not preempt. A constant zero from an engine that declares
/// it has no preemption concept is a true zero, distinct from ground rule 3's "absence is a
/// finding, not a zero." The value is kept (StrataFieldMappingTests.PreemptionsTotal_...) but
/// never built into a feature or presented as a health signal: as of 2026-11-30 nothing under
/// src/Dashboard.Web mentions "preempt" at all (grep -rni "preempt" src/Dashboard.Web), which
/// is why this unit is one test plus a paragraph rather than a UI change.</summary>
public class StrataPreemptionsTests
{
    [Fact]
    public void StrataPreemptions_AreAnExplainedZeroNotAnAbsence()
    {
        var model = PrometheusParser.Parse(StrataFixtures.Read("metrics_prometheus.txt")).PickPrimary();
        Assert.NotNull(model);
        Assert.Equal(0.0, model!.PreemptionsTotal);
    }
}
