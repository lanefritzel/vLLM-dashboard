using Dashboard.Core.Models;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>Holds one long-lived SSE connection to a single Xenithium instance's
/// <c>GET /xenithium/v1/events?interval_ms=500</c> (Xenithium Integration doc, section 4.6) and
/// calls <paramref name="onTick"/>'s equivalent (see <see cref="RunAsync"/>) for every tick it
/// reads, passing along its decode-step fields and tokens_per_step too when the tick carries
/// them (not every tick body is guaranteed to, so those four are nullable), plus
/// <paramref name="onSlots"/> whenever the tick carries a <c>slots</c> array -- kept as a
/// separate callback rather than a sixth/seventh onTick parameter, since a list doesn't fit the
/// same "one more nullable double" shape as everything else. Deliberately a single connection
/// attempt per call -- reconnect policy (retry delay, giving up while an instance is inactive)
/// belongs to the caller's loop (Dashboard.Web's own per-instance hosted service), same split
/// as <see cref="Dashboard.Infrastructure.Scrapers.PrometheusTextSource"/> vs. its own caller's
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
    public async Task RunAsync(
        string engineBaseUrl,
        Action<double, double?, double?, double?, double?, DateTime> onTick,
        Action<IReadOnlyList<XenithiumSlot>, DateTime> onSlots,
        CancellationToken ct)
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
            // integration reads (section 12.4).
            if (!line.StartsWith("data:", StringComparison.Ordinal))
                continue;

            var payload = line["data:".Length..].TrimStart();
            var now = DateTime.UtcNow;
            // Independent of each other (code review, 2026-12-23): onSlots used to fire only
            // inside the TryParseGenTokS branch below, so a tick with a slots array but no
            // (or non-numeric) gen_tok_s never reached the Active-streams table at all.
            if (XenithiumLiveTick.TryParseSlots(payload, out var slots))
                onSlots(slots, now);
            if (XenithiumLiveTick.TryParseGenTokS(payload, out var tokS))
            {
                double? p50Ms = null, p95Ms = null, floorMs = null;
                if (XenithiumLiveTick.TryParseDecodeStep(payload, out var p50v, out var p95v, out var floorv))
                {
                    p50Ms = p50v;
                    p95Ms = p95v;
                    floorMs = floorv;
                }
                double? tokensPerStep = XenithiumLiveTick.TryParseTokensPerStep(payload, out var tpsv) ? tpsv : null;
                onTick(tokS, p50Ms, p95Ms, floorMs, tokensPerStep, now);
            }
        }
    }
}
