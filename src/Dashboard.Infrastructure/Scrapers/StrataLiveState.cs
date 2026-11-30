using System.Globalization;
using System.Text.RegularExpressions;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>S3.3: reads Strata's own <c>strata:live_state</c> Prometheus gauge directly off
/// the raw body -- deliberately outside <see cref="PrometheusParser"/>/<see cref="ParsedModelMetrics"/>/
/// MetricsSnapshot (S2.7's refusal to widen the shared, engine-neutral contract). Four states
/// are confirmed live against a real instance (S0): <c>unloaded</c>, <c>idle</c>, <c>reading</c>,
/// <c>generating</c>. <c>queued</c>/<c>error</c> are not confirmed, so this parser never invents
/// them -- it returns whatever label the body itself sets to 1.</summary>
public static class StrataLiveState
{
    private static readonly Regex LiveStateLine = new(
        """^strata:live_state\{[^}]*state="([^"]+)"[^}]*\}\s+(\d+(?:\.\d+)?)\s*$""",
        RegexOptions.Multiline | RegexOptions.Compiled);

    /// <summary>The one state label whose sample reads 1 (Strata emits one sample per state,
    /// exactly one at a time), or null if the gauge is absent from this body entirely.</summary>
    public static string? Parse(string prometheusBody)
    {
        foreach (Match m in LiveStateLine.Matches(prometheusBody))
        {
            if (double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v == 1.0)
                return m.Groups[1].Value;
        }

        return null;
    }
}
