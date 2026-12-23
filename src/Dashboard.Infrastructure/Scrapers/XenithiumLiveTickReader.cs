namespace Dashboard.Infrastructure.Scrapers;

/// <summary>Holds one long-lived SSE connection to a single Xenithium instance's
/// <c>GET /xenithium/v1/events?interval_ms=500</c> (Xenithium Integration doc, section 4.6) and
/// calls <paramref name="onTick"/>'s equivalent (see <see cref="RunAsync"/>) for every
/// <c>gen_tok_s</c> it reads. Deliberately a single connection attempt per call -- reconnect
/// policy (retry delay, giving up while an instance is inactive) belongs to the caller's loop
/// (Dashboard.Web's own per-instance hosted service), same split as
/// <see cref="Dashboard.Infrastructure.Scrapers.PrometheusTextSource"/> vs. its own caller's
/// polling loop.</summary>
public sealed class XenithiumLiveTickReader
{
    private readonly IHttpClientFactory _httpFactory;

    public XenithiumLiveTickReader(IHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    /// <summary>Connects once and reads until the stream ends, the server closes it, or
    /// <paramref name="ct"/> is cancelled. Throws on a connection failure -- the caller's loop
    /// decides how long to wait before trying again, same as every other engine's scrape loop.</summary>
    public async Task RunAsync(string engineBaseUrl, Action<double, DateTime> onTick, CancellationToken ct)
    {
        var url = engineBaseUrl.TrimEnd('/') + "/xenithium/v1/events?interval_ms=500";
        using var client = _httpFactory.CreateClient("xenithium-stream");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Accept", "text/event-stream");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);

        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null)
                return; // server closed the stream -- caller reconnects

            // SSE data lines only; "event:"/"id:"/comment/blank lines carry nothing this
            // integration reads (section 12.4's "reads only gen_tok_s" scope).
            if (!line.StartsWith("data:", StringComparison.Ordinal))
                continue;

            var payload = line["data:".Length..].TrimStart();
            if (XenithiumLiveTick.TryParseGenTokS(payload, out var tokS))
                onTick(tokS, DateTime.UtcNow);
        }
    }
}
