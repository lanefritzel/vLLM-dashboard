using Dashboard.Infrastructure.Scrapers;

namespace Dashboard.Core.Tests;

public class PrometheusParserTests
{
    [Fact]
    public void Parse_SumsAcrossEngines_GroupsByModel()
    {
        var body =
            "# HELP vllm:num_requests_running Number of running requests.\n" +
            "# TYPE vllm:num_requests_running gauge\n" +
            "vllm:num_requests_running{model_name=\"qwen3.8-vllm\",engine=\"0\"} 3\n" +
            "vllm:num_requests_running{model_name=\"qwen3.8-vllm\",engine=\"1\"} 2\n" +
            "vllm:num_requests_waiting{model_name=\"qwen3.8-vllm\"} 0\n" +
            "vllm:kv_cache_usage_perc{model_name=\"qwen3.8-vllm\"} 0.42\n" +
            "vllm:generation_tokens_total{model_name=\"qwen3.8-vllm\",engine=\"0\"} 100\n" +
            "vllm:generation_tokens_total{model_name=\"qwen3.8-vllm\",engine=\"1\"} 50\n" +
            "vllm:time_to_first_token_seconds_sum{model_name=\"qwen3.8-vllm\"} 1.5\n" +
            "vllm:time_to_first_token_seconds_count{model_name=\"qwen3.8-vllm\"} 3\n" +
            "vllm:http_request_duration_seconds_bucket{model_name=\"x\",le=\"0.1\"} 5\n";

        var result = PrometheusParser.Parse(body);

        Assert.Single(result.Models);
        var m = result.Models["qwen3.8-vllm"];
        Assert.NotNull(m.Running); Assert.Equal(5, m.Running!.Value, 1e-6);       // 3 + 2 across engines
        Assert.NotNull(m.Waiting); Assert.Equal(0, m.Waiting!.Value, 1e-6);
        Assert.NotNull(m.KvPct); Assert.Equal(42.0, m.KvPct!.Value, 1e-6);
        Assert.NotNull(m.GenTokensTotal); Assert.Equal(150, m.GenTokensTotal!.Value, 1e-6); // 100 + 50
        Assert.NotNull(m.TtftSum); Assert.Equal(1.5, m.TtftSum!.Value, 1e-6);
        Assert.NotNull(m.TtftCount); Assert.Equal(3, m.TtftCount!.Value, 1e-6);
    }

    [Fact]
    public void Parse_ReadsSpecDecodeCounters_SummedAcrossEngines()
    {
        var body =
            "vllm:spec_decode_num_draft_tokens_total{model_name=\"m\",engine=\"0\"} 70000\n" +
            "vllm:spec_decode_num_draft_tokens_total{model_name=\"m\",engine=\"1\"} 40781\n" +
            "vllm:spec_decode_num_accepted_tokens_total{model_name=\"m\",engine=\"0\"} 56000\n" +
            "vllm:spec_decode_num_accepted_tokens_total{model_name=\"m\",engine=\"1\"} 30678\n";

        var result = PrometheusParser.Parse(body);

        var m = result.Models["m"];
        Assert.NotNull(m.SpecDraftTokensTotal); Assert.Equal(110781, m.SpecDraftTokensTotal!.Value, 1e-6);
        Assert.NotNull(m.SpecAcceptedTokensTotal); Assert.Equal(86678, m.SpecAcceptedTokensTotal!.Value, 1e-6);
    }

    [Fact]
    public void Parse_EstimatesTtftP95_FromHistogramBuckets()
    {
        // 100 observations total; cumulative counts 50/90/100/100 at le 0.1/0.5/1.0/+Inf.
        // rank = 0.95*100 = 95, which lands between the 0.5 (cum 90) and 1.0 (cum 100)
        // buckets: frac = (95-90)/10 = 0.5 -> 0.5 + 0.5*(1.0-0.5) = 0.75.
        var body =
            "vllm:time_to_first_token_seconds_bucket{model_name=\"m\",le=\"0.1\"} 50\n" +
            "vllm:time_to_first_token_seconds_bucket{model_name=\"m\",le=\"0.5\"} 90\n" +
            "vllm:time_to_first_token_seconds_bucket{model_name=\"m\",le=\"1.0\"} 100\n" +
            "vllm:time_to_first_token_seconds_bucket{model_name=\"m\",le=\"+Inf\"} 100\n" +
            "vllm:time_to_first_token_seconds_count{model_name=\"m\"} 100\n" +
            "vllm:time_to_first_token_seconds_sum{model_name=\"m\"} 42\n";

        var m = PrometheusParser.Parse(body).Models["m"];

        Assert.NotNull(m.TtftP95);
        Assert.Equal(0.75, m.TtftP95!.Value, 1e-6);
    }

    [Fact]
    public void Parse_SumsTtftBuckets_AcrossLabelDims_LikeEveryOtherMetric()
    {
        // Same shape as engine="0"/"1" summing for num_requests_running -- two engines'
        // buckets for the same model add together before the quantile is estimated.
        var body =
            "vllm:time_to_first_token_seconds_bucket{model_name=\"m\",engine=\"0\",le=\"1.0\"} 50\n" +
            "vllm:time_to_first_token_seconds_bucket{model_name=\"m\",engine=\"1\",le=\"1.0\"} 50\n" +
            "vllm:time_to_first_token_seconds_bucket{model_name=\"m\",engine=\"0\",le=\"+Inf\"} 50\n" +
            "vllm:time_to_first_token_seconds_bucket{model_name=\"m\",engine=\"1\",le=\"+Inf\"} 50\n" +
            "vllm:time_to_first_token_seconds_count{model_name=\"m\"} 100\n";

        var m = PrometheusParser.Parse(body).Models["m"];

        // All 100 observations land in the single le=1.0 bucket (bounds [0, 1.0]), so rank 95
        // interpolates to 0.95 within it: frac = (95-0)/100 = 0.95 -> 0 + 0.95*(1.0-0) = 0.95.
        Assert.NotNull(m.TtftP95);
        Assert.Equal(0.95, m.TtftP95!.Value, 1e-6);
    }

    [Fact]
    public void Parse_LeavesTtftP95Null_WithoutACountLine()
    {
        // No _count line means no model entry exists at all to attach a p95 estimate to
        // (same as the bare-bucket-line case in Parse_SkipsBuckets_Comments_AndBlankLines).
        var body = "vllm:time_to_first_token_seconds_bucket{model_name=\"m\",le=\"1.0\"} 10\n";
        Assert.False(PrometheusParser.Parse(body).Models.ContainsKey("m"));

        // With other metrics present (so the model entry exists) but no _count line, the
        // bucket data still can't be turned into a percentile.
        var withOtherMetrics =
            "vllm:time_to_first_token_seconds_bucket{model_name=\"m\",le=\"1.0\"} 10\n" +
            "vllm:num_requests_running{model_name=\"m\"} 1\n";
        var m = PrometheusParser.Parse(withOtherMetrics).Models["m"];
        Assert.Null(m.TtftP95);
    }

    [Fact]
    public void Parse_SkipsBuckets_Comments_AndBlankLines()
    {
        var body = "vllm:http_request_duration_seconds_bucket{model_name=\"x\",le=\"0.1\"} 5\n\n# comment only\n";
        var result = PrometheusParser.Parse(body);
        Assert.False(result.Models.ContainsKey("x"));
        Assert.Empty(result.Models);
    }

    [Fact]
    public void Parse_NeverThrows_OnNullOrMalformed()
    {
        Assert.Empty(PrometheusParser.Parse(null).Models);
        Assert.Empty(PrometheusParser.Parse("   \n\n# only comments\n").Models);

        var weird = PrometheusParser.Parse("garbage no value\n{broken label 1.0\nvllm:num_requests_running 2x\n");
        Assert.Empty(weird.Models);
    }

    [Fact]
    public void Parse_LegacyGpuCacheUsageScalesBy100_OnlyIfPrimaryAbsent()
    {
        var legacyOnly = PrometheusParser.Parse("vllm:gpu_cache_usage_avg{model_name=\"m\"} 0.5\n").PickPrimary();
        Assert.NotNull(legacyOnly);
        Assert.NotNull(legacyOnly!.KvPct);
        Assert.Equal(50.0, legacyOnly.KvPct!.Value, 1e-6);

        var both = PrometheusParser.Parse(
            "vllm:kv_cache_usage_perc{model_name=\"m\"} 0.7\n" +
            "vllm:gpu_cache_usage_avg{model_name=\"m\"} 0.5\n").PickPrimary();
        Assert.NotNull(both);
        Assert.NotNull(both!.KvPct);
        Assert.Equal(70.0, both.KvPct!.Value, 1e-6); // primary wins over legacy
    }

    [Fact]
    public void PickPrimary_ReturnsMostPopulatedModel()
    {
        var body =
            "vllm:num_requests_running{model_name=\"a\"} 1\n" +
            "vllm:num_requests_waiting{model_name=\"a\"} 2\n" +
            "vllm:kv_cache_usage_perc{model_name=\"a\"} 0.5\n" +
            "vllm:num_requests_running{model_name=\"b\"} 1\n";

        var result = PrometheusParser.Parse(body);
        Assert.Equal(2, result.Models.Count);
        Assert.Equal("a", result.PickPrimary()!.ModelName);
    }

    [Fact]
    public void Parse_MetricWithoutModelNameFallsBackToEmpty()
    {
        var result = PrometheusParser.Parse("vllm:num_requests_running 4\n");
        Assert.Single(result.Models);
        var m = result.PickPrimary()!;
        Assert.Equal("", m.ModelName);
        Assert.NotNull(m.Running);
        Assert.Equal(4, m.Running!.Value, 1e-6);
    }
}
