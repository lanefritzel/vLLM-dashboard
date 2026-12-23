using System.Text.Json;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>Parses one SSE <c>tick</c> event's JSON body from Xenithium's own
/// <c>GET /xenithium/v1/events</c> stream (Xenithium Integration doc, section 4.6 -- schema
/// <c>xenithium.tick/1</c>, a real capture confirmed live: <c>{"schema":"xenithium.tick/1",...,
/// "gen_tok_s":182.23,...}</c>). Deliberately reads only <c>gen_tok_s</c> -- the one field this
/// integration currently has a use for (section 12.4); every other tick field (step_ms, kv,
/// queue, slots) is left unread rather than threaded through a parser nothing consumes yet.</summary>
public static class XenithiumLiveTick
{
    /// <summary>True and sets <paramref name="genTokensPerSecond"/> only for a tick event body
    /// that actually carries a numeric <c>gen_tok_s</c> -- a <c>state</c>/<c>alert</c>/<c>request</c>
    /// event, or any body this isn't the shape of, is simply not a tick and returns false.</summary>
    public static bool TryParseGenTokS(string eventDataJson, out double genTokensPerSecond)
    {
        genTokensPerSecond = 0;
        try
        {
            using var doc = JsonDocument.Parse(eventDataJson);
            if (doc.RootElement.TryGetProperty("gen_tok_s", out var value) &&
                value.ValueKind is JsonValueKind.Number &&
                value.TryGetDouble(out var v))
            {
                genTokensPerSecond = v;
                return true;
            }
        }
        catch (JsonException)
        {
            // Not a JSON object (or a mid-stream partial line) -- not a tick we can read.
        }
        return false;
    }
}
