namespace Dashboard.Infrastructure.Scrapers;

/// <summary>S3.3: a Strata-only, read-only fetch of <c>strata:live_state</c>, kept entirely
/// separate from <see cref="StrataPrometheusSource"/>'s normal scrape -- the live-state tile
/// reads this directly rather than threading an engine-only value through MetricsSnapshot
/// (S2.7). A failed or unreachable read returns null; the caller (the Overview page's grace
/// window) decides whether that means "hold the last known state" or "truly unknown."</summary>
public sealed class StrataLiveStateReader
{
    private readonly string _metricsUrl;
    private readonly IHttpClientFactory _httpFactory;

    public StrataLiveStateReader(string metricsUrl, IHttpClientFactory httpFactory)
    {
        _metricsUrl = PrometheusTextSource.NormalizeMetricsUrl(metricsUrl);
        _httpFactory = httpFactory;
    }

    public async Task<string?> ReadAsync(CancellationToken ct = default)
    {
        using var client = _httpFactory.CreateClient("metrics");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _metricsUrl);
            request.Headers.TryAddWithoutValidation("Accept", "text/plain; version=0.0.4");
            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync(ct);
            return StrataLiveState.Parse(body);
        }
        catch
        {
            return null;
        }
    }
}
