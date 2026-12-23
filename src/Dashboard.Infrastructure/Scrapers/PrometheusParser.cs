using System.Globalization;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>Raw parsed metric values for a single model, pre-aggregation.</summary>
public sealed class ParsedModelMetrics
{
    public string ModelName { get; init; } = "";

    public double? Running { get; set; }
    public double? Waiting { get; set; }
    public double? KvPct { get; set; }

    public double? GenTokensTotal { get; set; }
    public double? PromptTokensTotal { get; set; }
    public double? ReqCountTotal { get; set; }
    public double? PreemptionsTotal { get; set; }
    public double? PrefixHitsTotal { get; set; }
    public double? PrefixQueriesTotal { get; set; }
    public double? SpecDraftTokensTotal { get; set; }
    public double? SpecAcceptedTokensTotal { get; set; }

    public double? TtftSum { get; set; }
    public double? TtftCount { get; set; }
    public double? TtftP95 { get; set; }
    public double? ItlSum { get; set; }
    public double? ItlCount { get; set; }
    public double? E2eSum { get; set; }
    public double? E2eCount { get; set; }
    public double? QueueSum { get; set; }
    public double? QueueCount { get; set; }

    // Live/instantaneous values, distinct from the cumulative counters above --
    // populated only by an engine that reports a real right-now rate/state rather
    // than one the aggregator would have to derive from a counter delta (Strata
    // does; vLLM/llama.cpp don't, and stay null). See the note on TryApply.
    public double? LiveTokensPerSec { get; set; }
    public string? LiveState { get; set; }

    public int PopulatedCount { get; set; }
}

/// <summary>Result of parsing one Prometheus /metrics body.</summary>
public sealed class PrometheusParseResult
{
    public Dictionary<string, ParsedModelMetrics> Models { get; } = new(StringComparer.Ordinal);

    public ParsedModelMetrics? PickPrimary()
    {
        ParsedModelMetrics? best = null;
        foreach (var m in Models.Values)
        {
            if (best is null || m.PopulatedCount > best.PopulatedCount)
                best = m;
        }
        return best;
    }
}

/// <summary>
/// Parses Prometheus text exposition format into per-model metric values.
/// Label-aware: groups by <c>model_name</c>, sums across <c>engine</c> (and any other
/// label dimension). Primary metric names win over legacy fallbacks. Never throws on
/// malformed input.
/// </summary>
public static class PrometheusParser
{
    public static PrometheusParseResult Parse(string? text)
    {
        var result = new PrometheusParseResult();
        if (string.IsNullOrWhiteSpace(text))
            return result;

        // Accumulator: (model, metricKey) -> summed value (sums across label dims).
        var accum = new Dictionary<(string Model, string Key), double>();

        // Bucket accumulator for the one histogram this parser estimates a percentile from
        // (TtftBucketBase, below): (model, le) -> cumulative count, summed across label dims
        // other than le the same way accum sums across e.g. engine. Every other histogram's
        // _bucket lines are still skipped entirely, same as before (buckets not used at MVP
        // for anything but this one percentile).
        var ttftBuckets = new Dictionary<(string Model, double Le), double>();

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#')
                continue;

            var parsed = TryParseDataLine(line);
            if (parsed is null)
                continue;

            var (name, value, modelName, labelsBlock) = parsed.Value;
            var model = string.IsNullOrEmpty(modelName) ? "_none" : modelName;

            if (name.EndsWith("_bucket", StringComparison.Ordinal))
            {
                if (name == TtftBucketMetric)
                {
                    var leText = ExtractLabel(labelsBlock, "le");
                    if (TryParseLe(leText, out var le))
                    {
                        var bucketKey = (model, le);
                        ttftBuckets[bucketKey] = ttftBuckets.TryGetValue(bucketKey, out var existingBucket)
                            ? existingBucket + value
                            : value;
                    }
                }
                continue; // every other histogram's buckets: not used at MVP
            }

            var dictKey = (model, name);
            if (accum.TryGetValue(dictKey, out var existing))
                accum[dictKey] = existing + value;
            else
                accum[dictKey] = value;
        }

        foreach (var ((model, key), value) in accum)
        {
            var m = result.Models.TryGetValue(model, out var existing)
                ? existing
                : result.Models[model] = new ParsedModelMetrics { ModelName = model == "_none" ? "" : model };

            if (TryApply(key, m, value))
                m.PopulatedCount++;
        }

        // p95 needs every bucket's final cumulative count and the model's total count (from
        // the TTFT _count line, already accumulated above), so this runs as its own pass once
        // both are complete rather than inline in the line loop.
        foreach (var modelGroup in ttftBuckets.GroupBy(kv => kv.Key.Model))
        {
            if (!result.Models.TryGetValue(modelGroup.Key, out var m) || m.TtftCount is not { } total || total <= 0)
                continue;
            var buckets = modelGroup.Select(kv => (Le: kv.Key.Le, CumulativeCount: kv.Value)).ToList();
            m.TtftP95 = EstimateHistogramQuantile(buckets, total, 0.95);
        }

        // strata:live_state is categorical (one line per possible state, exactly one
        // reading 1), not summable like everything else above -- StrataLiveState already
        // has the tested regex for "which one reads 1," so it's reused here rather than
        // duplicated. Engines that don't emit it (everything but Strata, today) leave
        // every model's LiveState null.
        var liveState = StrataLiveState.Parse(text);
        if (liveState is not null)
        {
            var primary = result.PickPrimary();
            if (primary is not null)
                primary.LiveState = liveState;
        }

        return result;
    }

    /// <summary>The only histogram this parser estimates a percentile from today (TTFT p95,
    /// Xenithium Integration doc section 6.3/13.3) -- vLLM, Strata and Xenithium all emit this
    /// exact name since they all speak the same vllm:-prefixed dialect (doc section 4.2).
    /// llama.cpp never reaches this parser (it has its own chunk-timings-based source), so no
    /// gating is needed here beyond the metric simply being present or absent.</summary>
    private const string TtftBucketMetric = "vllm:time_to_first_token_seconds_bucket";

    private static (string Name, double Value, string ModelName, string LabelsBlock)? TryParseDataLine(string line)
    {
        int labelStart = line.IndexOf('{');
        string head;
        string labelsBlock = "";
        string tail;

        if (labelStart >= 0)
        {
            int labelEnd = line.IndexOf('}', labelStart);
            if (labelEnd < 0)
                return null;
            head = line.Substring(0, labelStart).Trim();
            labelsBlock = line.Substring(labelStart + 1, labelEnd - labelStart - 1);
            tail = line.Substring(labelEnd + 1).Trim();
        }
        else
        {
            head = line;
            tail = "";
        }

        if (head.Length == 0)
            return null;

        int space = head.IndexOfAny(new[] { ' ', '\t' });
        string name = space < 0 ? head : head.Substring(0, space).Trim();
        if (name.Length == 0)
            return null;

        string valueText = tail.Length > 0 ? tail : (space < 0 ? "" : head.Substring(space + 1).Trim());
        if (!double.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return null; // NaN/+Inf/empty -> skip

        string modelName = ExtractLabel(labelsBlock, "model_name");
        return (name, value, modelName, labelsBlock);
    }

    private static string ExtractLabel(string labelsBlock, string labelName)
    {
        if (labelsBlock.Length == 0)
            return "";
        var search = labelName + "=\"";
        int idx = labelsBlock.IndexOf(search, StringComparison.Ordinal);
        if (idx < 0)
            return "";
        int start = idx + search.Length;
        int end = labelsBlock.IndexOf('"', start);
        if (end < 0)
            return "";
        return labelsBlock.Substring(start, end - start);
    }

    private static bool TryParseLe(string leText, out double le)
    {
        if (leText == "+Inf")
        {
            le = double.PositiveInfinity;
            return true;
        }
        return double.TryParse(leText, NumberStyles.Float, CultureInfo.InvariantCulture, out le);
    }

    /// <summary>Estimates a quantile from a Prometheus classic histogram's cumulative bucket
    /// counts via the same linear-interpolation-within-the-matching-bucket method
    /// <c>histogram_quantile</c> itself uses: find the first bucket whose cumulative count
    /// reaches the target rank, then interpolate between that bucket's lower and upper bounds
    /// assuming observations are spread evenly within it. Buckets below the lowest boundary are
    /// treated as starting at 0 (Prometheus histograms bucket non-negative observations). A rank
    /// that only the +Inf bucket reaches can't be interpolated past the last finite boundary, so
    /// that boundary is returned as the closest estimate.</summary>
    private static double? EstimateHistogramQuantile(IReadOnlyList<(double Le, double CumulativeCount)> buckets, double totalCount, double quantile)
    {
        if (totalCount <= 0 || buckets.Count == 0)
            return null;

        var sorted = buckets.OrderBy(b => b.Le).ToList();
        double rank = quantile * totalCount;
        double prevLe = 0;
        double prevCount = 0;

        foreach (var (le, cumulativeCount) in sorted)
        {
            if (cumulativeCount >= rank)
            {
                if (double.IsPositiveInfinity(le))
                    return prevLe;
                double bucketCount = cumulativeCount - prevCount;
                if (bucketCount <= 0)
                    return le;
                double frac = (rank - prevCount) / bucketCount;
                return prevLe + frac * (le - prevLe);
            }
            prevLe = le;
            prevCount = cumulativeCount;
        }
        return prevLe; // rank exceeds every bucket's count -- a mismatch with the _count line
    }

    /// <summary>S2.7 originally refused any <c>strata:*</c> case here, keeping MetricsSnapshot
    /// engine-neutral by construction. Revisited: a live check against a real instance showed
    /// Strata's own UI gets a smooth live tok/s precisely because it reads
    /// <c>strata:live_tok_s</c> -- a true instantaneous gauge -- while this dashboard was instead
    /// computing a rate from <c>vllm:generation_tokens_total</c>, a counter Strata only advances
    /// on request completion (flat zero during generation, one large spike at the end). The case
    /// below stays engine-neutral in shape (a live rate any engine could report, stored in a
    /// plain nullable field) even though only Strata's metric name populates it today -- gpu_util
    /// and the rest of strata:* still don't belong here, only this one live rate.</summary>
    private static bool TryApply(string key, ParsedModelMetrics m, double value)
    {
        switch (key)
        {
            case "strata:live_tok_s": m.LiveTokensPerSec = value; return true;
            case "vllm:num_requests_running": m.Running = value; return true;
            case "vllm:num_requests_waiting": m.Waiting = value; return true;

            // Despite the "_perc" name, vLLM emits this as a 0-1 fraction ("1 means 100
            // percent usage" per its own HELP text) — a real incident found the
            // dashboard silently displaying e.g. 21% KV usage as "0.2%" for as long as
            // this went unscaled, with existing tests actively asserting the wrong
            // (unscaled) value rather than catching it.
            case "vllm:kv_cache_usage_perc": m.KvPct = value * 100.0; return true;
            case "vllm:gpu_cache_usage_avg":
                m.KvPct ??= value * 100.0; // legacy 0-1 scale, only if primary absent
                return true;

            case "vllm:generation_tokens_total": m.GenTokensTotal = value; return true;
            case "vllm:num_tokens_generated": m.GenTokensTotal ??= value; return true;
            case "vllm:prompt_tokens_total": m.PromptTokensTotal = value; return true;
            case "vllm:num_prompt_tokens": m.PromptTokensTotal ??= value; return true;

            case "vllm:e2e_request_latency_seconds_count":
                m.ReqCountTotal ??= value;
                m.E2eCount = value;
                return true;
            case "vllm:request_success_total":
                m.ReqCountTotal ??= value; return true;

            case "vllm:time_to_first_token_seconds_sum": m.TtftSum = value; return true;
            case "vllm:time_to_first_token_seconds_count": m.TtftCount = value; return true;

            case "vllm:request_time_per_output_token_seconds_sum": m.ItlSum ??= value; return true;
            case "vllm:request_time_per_output_token_seconds_count": m.ItlCount ??= value; return true;
            case "vllm:inter_token_latency_seconds_sum": m.ItlSum ??= value; return true;
            case "vllm:inter_token_latency_seconds_count": m.ItlCount ??= value; return true;

            case "vllm:e2e_request_latency_seconds_sum": m.E2eSum = value; return true;
            case "vllm:request_queue_time_seconds_sum": m.QueueSum = value; return true;
            case "vllm:request_queue_time_seconds_count": m.QueueCount = value; return true;

            case "vllm:prefix_cache_hits_total": m.PrefixHitsTotal = value; return true;
            case "vllm:prefix_cache_queries_total": m.PrefixQueriesTotal = value; return true;
            case "vllm:num_preemptions_total": m.PreemptionsTotal = value; return true;

            // Speculative-decoding counters (Xenithium Integration doc, section 4.2's endpoint
            // table: present on /metrics, "no (present, unmapped)" until now). Only the two
            // totals needed for a draft-acceptance ratio are read here -- num_drafts_total and
            // the per-draft-position breakdown (_per_pos_total) are real counters too, but
            // nothing in this codebase consumes them yet, so they stay unmapped like every
            // other unused metric (same "don't thread it through a parser nothing reads"
            // principle as XenithiumLiveTick's doc comment).
            case "vllm:spec_decode_num_draft_tokens_total": m.SpecDraftTokensTotal = value; return true;
            case "vllm:spec_decode_num_accepted_tokens_total": m.SpecAcceptedTokensTotal = value; return true;
        }
        return false;
    }
}
