namespace Dashboard.Core.Abstractions;

/// <summary>The latest <c>gen_tok_s</c> value Xenithium's own SSE tick stream has reported for a
/// given instance (Xenithium Integration doc, section 4.6 -- the only place Xenithium reports an
/// instantaneous tok/s; there is no such gauge on <c>/metrics</c>, section 6.4). Written by a
/// long-lived SSE reader (one per Xenithium instance), read by the normal metrics scrape so it
/// can merge the value onto an otherwise-ordinary <c>MetricsSnapshot.LiveTokensPerSec</c> --
/// the same already-engine-neutral field Strata's own <c>strata:live_tok_s</c> gauge feeds
/// (Dashboard.Infrastructure.Scrapers.PrometheusParser), so no UI change is needed for either
/// engine to show it.</summary>
public interface IXenithiumLiveTickCache
{
    /// <summary>Records the latest tick for this source id (see <c>InstanceSourceId.For</c>).</summary>
    void Set(string sourceId, double genTokensPerSecond, DateTime atUtc);

    /// <summary>The latest value for this source id, or null if there has never been one or the
    /// last one is older than the grace window -- same "hold briefly, then admit unknown" rule
    /// as Dashboard.Web.Metrics.StrataLiveStateDisplay, so a momentary SSE drop doesn't flash
    /// the tile to empty.</summary>
    double? TryGet(string sourceId, DateTime nowUtc);

    /// <summary>Records the latest decode-step reading for this source id (tick fields
    /// <c>step_ms.p50</c>/<c>step_ms.p95</c>/<c>decode_floor_ms</c>) -- the only place Xenithium
    /// reports per-step decode timing; there is no such gauge on <c>/metrics</c>.</summary>
    void SetDecodeStep(string sourceId, double stepP50Ms, double stepP95Ms, double decodeFloorMs, DateTime atUtc);

    /// <summary>The latest decode-step reading for this source id, or null if there has never
    /// been one or the last one is older than the grace window -- same hold-briefly rule as
    /// <see cref="TryGet"/>.</summary>
    (double P50Ms, double P95Ms, double FloorMs)? TryGetDecodeStep(string sourceId, DateTime nowUtc);

    /// <summary>Records the latest <c>tokens_per_step</c> reading for this source id.</summary>
    void SetTokensPerStep(string sourceId, double tokensPerStep, DateTime atUtc);

    /// <summary>The latest <c>tokens_per_step</c> reading for this source id, or null if there
    /// has never been one or the last one is older than the grace window -- same hold-briefly
    /// rule as <see cref="TryGet"/>.</summary>
    double? TryGetTokensPerStep(string sourceId, DateTime nowUtc);

    /// <summary>Records the latest <c>slots</c> reading for this source id -- every active
    /// generation stream Xenithium's own console table shows, as of this tick.</summary>
    void SetSlots(string sourceId, IReadOnlyList<Dashboard.Core.Models.XenithiumSlot> slots, DateTime atUtc);

    /// <summary>The latest <c>slots</c> reading for this source id, or null if there has never
    /// been one or the last one is older than the grace window -- same hold-briefly rule as
    /// <see cref="TryGet"/>. An empty (non-null) list is a real reading: zero active streams.</summary>
    IReadOnlyList<Dashboard.Core.Models.XenithiumSlot>? TryGetSlots(string sourceId, DateTime nowUtc);
}
