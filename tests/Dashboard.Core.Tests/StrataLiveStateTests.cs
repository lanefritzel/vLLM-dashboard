using Dashboard.Infrastructure.Scrapers;

namespace Dashboard.Core.Tests;

/// <summary>S3.3: StrataLiveState reads strata:live_state off the raw Prometheus body,
/// entirely outside PrometheusParser/MetricsSnapshot (S2.7's refusal).</summary>
public class StrataLiveStateTests
{
    [Fact]
    public void Parse_ReturnsTheStateWhoseSampleIsOne()
    {
        var body = """
            strata:live_state{model_name="m",state="unloaded"} 0
            strata:live_state{model_name="m",state="idle"} 0
            strata:live_state{model_name="m",state="reading"} 1
            strata:live_state{model_name="m",state="generating"} 0
            """;
        Assert.Equal("reading", StrataLiveState.Parse(body));
    }

    [Fact]
    public void Parse_ReturnsNull_WhenTheGaugeIsAbsentEntirely()
    {
        var body = "vllm:num_requests_running{model_name=\"m\"} 0\n";
        Assert.Null(StrataLiveState.Parse(body));
    }

    [Fact]
    public void Parse_AgainstTheRealS0Capture_ReadsIdle()
    {
        // The S0 capture was taken against an idle, serving instance.
        var body = StrataFixtures.Read("metrics_prometheus.txt");
        Assert.Equal("idle", StrataLiveState.Parse(body));
    }
}
