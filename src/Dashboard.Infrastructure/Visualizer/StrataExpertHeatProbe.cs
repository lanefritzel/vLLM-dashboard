using System.Net;
using System.Text.Json;
using Dashboard.Core.Models;

namespace Dashboard.Infrastructure.Visualizer;

/// <summary>S5.1: GET /api/expert-heat and classify the answer into the five states a
/// reader actually needs distinguished -- see ExpertHeatState. "Unavailable" is reserved
/// for NotReachable; every other state is an honest answer the engine gave, not a failure.
/// This probe does not read rank[] -- that is S5.2/S5.3's job, once a state is Available.</summary>
public sealed class StrataExpertHeatProbe
{
    private readonly string _baseUrl;
    private readonly IHttpClientFactory _httpFactory;

    public StrataExpertHeatProbe(string baseUrl, IHttpClientFactory httpFactory)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _httpFactory = httpFactory;
    }

    public async Task<ExpertHeatCapability> ProbeAsync(CancellationToken ct = default)
    {
        using var client = _httpFactory.CreateClient("metrics");
        HttpStatusCode statusCode;
        string body;
        try
        {
            using var response = await client.GetAsync(_baseUrl + "/api/expert-heat", ct);
            statusCode = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ExpertHeatCapability(ExpertHeatState.NotReachable, Shorten(ex));
        }

        using var doc = TryParse(body);
        if (doc is null)
            return new ExpertHeatCapability(ExpertHeatState.NotReachable, "The endpoint did not answer JSON.");

        var root = doc.RootElement;

        if (statusCode == HttpStatusCode.NotFound)
        {
            // The engine's own sentence, not a paraphrase -- e.g. "this model does not save
            // its expert profile (expert_profile_save in its config)".
            var message = root.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var msg)
                ? msg.GetString()
                : null;
            return new ExpertHeatCapability(ExpertHeatState.NotConfigured, message ?? "This model does not save its expert profile.");
        }

        if ((int)statusCode is < 200 or >= 300)
            return new ExpertHeatCapability(ExpertHeatState.NotReachable, $"The endpoint answered HTTP {(int)statusCode}.");

        // 200 past this point: configured, in one of three shapes (section 5 of the S5 doc).
        if (root.TryGetProperty("error", out var tooLargeErr))
            return new ExpertHeatCapability(ExpertHeatState.TooLarge, tooLargeErr.GetString() ?? "The saved profile is too large to show.");

        var savedAt = root.TryGetProperty("saved_at", out var sa) && sa.ValueKind != JsonValueKind.Null ? sa.GetString() : null;
        if (savedAt is null)
        {
            var everyMin = root.TryGetProperty("every_min", out var em) ? em.GetInt32() : (int?)null;
            return new ExpertHeatCapability(ExpertHeatState.NotSavedYet,
                everyMin is { } m ? $"The profile is still being built. It saves every {m} minutes." : "The profile is still being built.");
        }

        return new ExpertHeatCapability(ExpertHeatState.Available, $"Saved at {savedAt}.");
    }

    private static JsonDocument? TryParse(string body)
    {
        try { return JsonDocument.Parse(body); }
        catch (JsonException) { return null; }
    }

    private static string Shorten(Exception ex)
    {
        var m = ex.Message;
        return m.Length > 160 ? m[..160] : m;
    }
}
