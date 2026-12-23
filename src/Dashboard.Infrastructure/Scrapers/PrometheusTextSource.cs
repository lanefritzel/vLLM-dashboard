using System.Net;
using System.Net.Http;
using Dashboard.Core.Models;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>Shared body behind <see cref="VllmPrometheusSource"/> and
/// <see cref="StrataPrometheusSource"/>: URL normalisation, the named client, the parse
/// call, the snapshot construction and the exception path are identical between engines
/// that speak the same Prometheus text format. The only two real differences -- the
/// Accept header sent, and the wording of the "nothing parsed" error -- are passed in
/// explicitly so neither engine's behaviour can silently drift onto the other's (S2.1).
/// A null accept header means "send none", which is vLLM's existing, unchanged request.</summary>
internal sealed class PrometheusTextSource
{
    private readonly string _metricsUrl;
    private readonly IHttpClientFactory _httpFactory;
    private readonly string? _acceptHeader;
    private readonly string _emptyBodyError;

    public PrometheusTextSource(string metricsUrl, IHttpClientFactory httpFactory, string? acceptHeader, string emptyBodyError)
    {
        _metricsUrl = NormalizeMetricsUrl(metricsUrl);
        _httpFactory = httpFactory;
        _acceptHeader = acceptHeader;
        _emptyBodyError = emptyBodyError;
    }

    /// <summary>Shared with <see cref="StrataLiveStateReader"/>, which needs the same
    /// trim-and-append-/metrics behaviour for its own, separate GET.</summary>
    internal static string NormalizeMetricsUrl(string baseOrFull)
    {
        var s = baseOrFull.Trim().TrimEnd('/');
        return s.EndsWith("/metrics", StringComparison.OrdinalIgnoreCase) ? s : s + "/metrics";
    }

    private HttpRequestMessage BuildRequest()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, _metricsUrl);
        if (_acceptHeader is not null)
            request.Headers.TryAddWithoutValidation("Accept", _acceptHeader);
        return request;
    }

    public async Task<MetricsSnapshot> ScrapeAsync(CancellationToken ct = default)
    {
        using var client = _httpFactory.CreateClient("metrics");
        string text;
        try
        {
            using var request = BuildRequest();
            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            text = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex)
        {
            return new MetricsSnapshot
            {
                Ts = DateTime.UtcNow,
                Up = false,
                Error = Shorten(ex),
            };
        }

        var parsed = PrometheusParser.Parse(text);
        var model = parsed.PickPrimary();
        if (model is null)
        {
            return new MetricsSnapshot
            {
                Ts = DateTime.UtcNow,
                Up = false,
                Error = _emptyBodyError,
            };
        }

        return new MetricsSnapshot
        {
            Ts = DateTime.UtcNow,
            Up = true,
            ModelName = model.ModelName,
            Running = model.Running,
            Waiting = model.Waiting,
            KvPct = model.KvPct,
            GenTokensTotal = model.GenTokensTotal,
            PromptTokensTotal = model.PromptTokensTotal,
            ReqCountTotal = model.ReqCountTotal,
            PreemptionsTotal = model.PreemptionsTotal,
            PrefixHitsTotal = model.PrefixHitsTotal,
            PrefixQueriesTotal = model.PrefixQueriesTotal,
            SpecDraftTokensTotal = model.SpecDraftTokensTotal,
            SpecAcceptedTokensTotal = model.SpecAcceptedTokensTotal,
            TtftSum = model.TtftSum,
            TtftCount = model.TtftCount,
            TtftP95Sec = model.TtftP95,
            ItlSum = model.ItlSum,
            ItlCount = model.ItlCount,
            E2eSum = model.E2eSum,
            E2eCount = model.E2eCount,
            QueueSum = model.QueueSum,
            QueueCount = model.QueueCount,
            LiveTokensPerSec = model.LiveTokensPerSec,
            LiveState = model.LiveState,
        };
    }

    public async Task<bool> HealthAsync(CancellationToken ct = default)
    {
        using var client = _httpFactory.CreateClient("metrics");
        try
        {
            using var request = BuildRequest();
            using var resp = await client.SendAsync(request, ct);
            return resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.NoContent;
        }
        catch
        {
            return false;
        }
    }

    private static string Shorten(Exception ex)
    {
        string msg = ex.Message;
        return msg.Length > 200 ? msg[..200] : msg;
    }
}
