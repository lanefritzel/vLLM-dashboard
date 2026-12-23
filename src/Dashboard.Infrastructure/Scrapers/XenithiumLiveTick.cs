using System.Text.Json;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>Parses one SSE <c>tick</c> event's JSON body from Xenithium's own
/// <c>GET /xenithium/v1/events</c> stream (Xenithium Integration doc, section 4.6 -- schema
/// <c>xenithium.tick/1</c>, a real capture confirmed live: <c>{"schema":"xenithium.tick/1",...,
/// "step_ms":{"p50":11.375,"p95":11.9375},"decode_floor_ms":4.769338066225166,
/// "tokens_per_step":2.2439,"gen_tok_s":182.23,...}</c>). Reads <c>gen_tok_s</c>, the decode-step
/// fields (<c>step_ms.p50</c>/<c>step_ms.p95</c>/<c>decode_floor_ms</c>) and
/// <c>tokens_per_step</c> -- the things this integration has a use for; every other tick field
/// (kv, queue, slots) is still left unread rather than threaded through a parser nothing
/// consumes.</summary>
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

    /// <summary>True and sets all three out parameters only when the tick body carries a
    /// numeric <c>step_ms.p50</c>, <c>step_ms.p95</c> and <c>decode_floor_ms</c> -- all three or
    /// none, since a partial reading (e.g. a step time with no floor to compare it against)
    /// isn't something the decode-step tile can show anything useful from.</summary>
    public static bool TryParseDecodeStep(string eventDataJson, out double stepP50Ms, out double stepP95Ms, out double decodeFloorMs)
    {
        stepP50Ms = 0;
        stepP95Ms = 0;
        decodeFloorMs = 0;
        try
        {
            using var doc = JsonDocument.Parse(eventDataJson);
            if (doc.RootElement.TryGetProperty("step_ms", out var stepMs) &&
                stepMs.ValueKind is JsonValueKind.Object &&
                stepMs.TryGetProperty("p50", out var p50) && p50.ValueKind is JsonValueKind.Number && p50.TryGetDouble(out var p50v) &&
                stepMs.TryGetProperty("p95", out var p95) && p95.ValueKind is JsonValueKind.Number && p95.TryGetDouble(out var p95v) &&
                doc.RootElement.TryGetProperty("decode_floor_ms", out var floor) &&
                floor.ValueKind is JsonValueKind.Number && floor.TryGetDouble(out var floorv))
            {
                stepP50Ms = p50v;
                stepP95Ms = p95v;
                decodeFloorMs = floorv;
                return true;
            }
        }
        catch (JsonException)
        {
            // Not a JSON object (or a mid-stream partial line) -- not a tick we can read.
        }
        return false;
    }

    /// <summary>True and sets <paramref name="tokensPerStep"/> only for a tick event body that
    /// actually carries a numeric <c>tokens_per_step</c> -- how many tokens speculative decoding
    /// is actually landing per decode step (drafted-and-accepted average), the live companion to
    /// the cumulative draft-acceptance ratio <c>PrometheusParser</c> derives from <c>/metrics</c>'
    /// <c>vllm:spec_decode_*</c> counters.</summary>
    public static bool TryParseTokensPerStep(string eventDataJson, out double tokensPerStep)
    {
        tokensPerStep = 0;
        try
        {
            using var doc = JsonDocument.Parse(eventDataJson);
            if (doc.RootElement.TryGetProperty("tokens_per_step", out var value) &&
                value.ValueKind is JsonValueKind.Number &&
                value.TryGetDouble(out var v))
            {
                tokensPerStep = v;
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
