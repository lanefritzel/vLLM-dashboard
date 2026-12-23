using Dashboard.Infrastructure.Scrapers;

namespace Dashboard.Core.Tests;

/// <summary>S2.2: a golden-fixture test pairs a captured body with the numbers the engine
/// itself displayed for that same body -- expectations traceable to the capture
/// (tests/fixtures/strata/MANIFEST.md), never to the parser's own output.</summary>
public class StrataMetricsGoldenFixtureTests
{
    [Fact]
    public void StrataCapture_MapsTheSharedFields()
    {
        var model = PrometheusParser.Parse(StrataFixtures.Read("metrics_prometheus.txt")).PickPrimary();

        Assert.NotNull(model);
        Assert.Equal("qwen3.8-flash-next-iq3_xxs", model!.ModelName);
        Assert.Equal(0.0, model.Running);
        Assert.Equal(0.0, model.Waiting);
        // KvPct is stored as a percent: the parser multiplies the 0-1 sample by 100.
        Assert.Equal(0.0, model.KvPct);
        Assert.Equal(250165, model.PromptTokensTotal);
        Assert.Equal(7195, model.GenTokensTotal);
        // vllm:request_success_total and vllm:e2e_request_latency_seconds_count agree (both 18)
        // in this capture -- TryApply's null-coalescing assignment means whichever the parser
        // sees first through dictionary iteration wins, and they can't disagree here.
        Assert.Equal(18, model.ReqCountTotal);
        Assert.Equal(211108, model.PrefixHitsTotal);
        Assert.Equal(250165, model.PrefixQueriesTotal);
        Assert.Equal(0.0, model.PreemptionsTotal);
        Assert.Equal(30.219662, model.TtftSum);
        Assert.Equal(18, model.TtftCount);
        Assert.Equal(106.1585, model.ItlSum);
        Assert.Equal(7177, model.ItlCount);
        Assert.Equal(136.004688, model.E2eSum);
        Assert.Equal(18, model.E2eCount);
        // This capture was taken idle -- see StrataFieldMappingTests for the non-zero/non-idle cases.
        Assert.Equal(0.0, model.LiveTokensPerSec);
        Assert.Equal("idle", model.LiveState);
        Assert.Equal(6135, model.SpecDraftTokensTotal);
        Assert.Equal(4061, model.SpecAcceptedTokensTotal);
    }

    [Fact]
    public void StrataCapture_HasNoQueueSample_SoTheFieldsStayNull()
    {
        // This capture has no vllm:request_queue_time_seconds_* lines at all -- a genuinely
        // absent sample, not a zero. The parser must leave these null rather than guess 0.
        var model = PrometheusParser.Parse(StrataFixtures.Read("metrics_prometheus.txt")).PickPrimary();
        Assert.Null(model!.QueueSum);
        Assert.Null(model.QueueCount);
    }

    [Fact]
    public void StrataCapture_UnknownNamesAreIgnoredNotGuessed()
    {
        // The capture carries most strata:* names (gpu_util, cpu, etc.) alongside the mapped
        // vllm:* and vllm:spec_decode_* names and the one mapped strata:* name. None of the
        // former are in PrometheusParser.TryApply, so they are dropped entirely -- never
        // approximated into a field the snapshot does have.
        var model = PrometheusParser.Parse(StrataFixtures.Read("metrics_prometheus.txt")).PickPrimary();
        Assert.NotNull(model);
        // PopulatedCount only counts names TryApply recognised: the 15 mapped vllm:* lines in
        // this capture (Running, Waiting, KvPct, PromptTokensTotal, GenTokensTotal, ReqCountTotal
        // via request_success_total, PrefixQueriesTotal, PrefixHitsTotal, PreemptionsTotal,
        // TtftSum, TtftCount, ItlSum, ItlCount, E2eSum, E2eCount) plus strata:live_tok_s (S2.7
        // revisited) plus the two vllm:spec_decode_* totals (confirmed live and non-zero in this
        // capture: EngineCapability.SpecDecode's own comment) -- never inflated by the other,
        // still-unmapped strata:* lines, which outnumber them in the raw body. live_state isn't
        // counted here: it's assigned straight onto the primary model after this loop, not
        // through TryApply.
        Assert.Equal(18, model!.PopulatedCount);
    }

    [Fact]
    public void StrataNativeJsonBody_IsNotPrometheusText_SoNothingParses()
    {
        // The fixture-level version of the S2.1 failure mode: a request made without the
        // Accept header gets Strata's native JSON dialect back, and the parser finds no
        // Prometheus lines in it at all. This is what makes the header decision testable
        // rather than a matter of taste.
        var result = PrometheusParser.Parse(StrataFixtures.Read("metrics_json.json"));
        Assert.Null(result.PickPrimary());
    }
}
