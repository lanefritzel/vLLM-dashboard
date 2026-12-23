using System.Collections.Concurrent;
using Dashboard.Core.Abstractions;
using Dashboard.Core.Models;

namespace Dashboard.Infrastructure.Scrapers;

/// <summary>In-process store of the latest tok/s tick per Xenithium instance (see
/// <see cref="IXenithiumLiveTickCache"/>). Registered as a singleton: written by
/// <see cref="XenithiumLiveTickReader"/>'s long-lived SSE loop (one per instance, run by
/// Dashboard.Web's own hosted service), read by <see cref="XenithiumPrometheusSource"/> on
/// every ordinary scrape.</summary>
public sealed class XenithiumLiveTickCache : IXenithiumLiveTickCache
{
    /// <summary>Same grace window as Dashboard.Web.Metrics.StrataLiveStateDisplay: a tick stream
    /// pauses between 500ms ticks (the interval_ms the reader requests), so 5s comfortably
    /// survives a couple of missed ticks or a brief reconnect without ever looking "live" when
    /// the stream has actually been down for a while.</summary>
    public static readonly TimeSpan GraceWindow = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<string, (double TokS, DateTime AtUtc)> _latest = new();
    private readonly ConcurrentDictionary<string, (double P50Ms, double P95Ms, double FloorMs, DateTime AtUtc)> _latestDecodeStep = new();
    private readonly ConcurrentDictionary<string, (double TokensPerStep, DateTime AtUtc)> _latestTokensPerStep = new();
    private readonly ConcurrentDictionary<string, (IReadOnlyList<XenithiumSlot> Slots, DateTime AtUtc)> _latestSlots = new();

    public void Set(string sourceId, double genTokensPerSecond, DateTime atUtc) =>
        _latest[sourceId] = (genTokensPerSecond, atUtc);

    public double? TryGet(string sourceId, DateTime nowUtc) =>
        _latest.TryGetValue(sourceId, out var entry) && nowUtc - entry.AtUtc < GraceWindow
            ? entry.TokS
            : null;

    public void SetDecodeStep(string sourceId, double stepP50Ms, double stepP95Ms, double decodeFloorMs, DateTime atUtc) =>
        _latestDecodeStep[sourceId] = (stepP50Ms, stepP95Ms, decodeFloorMs, atUtc);

    public (double P50Ms, double P95Ms, double FloorMs)? TryGetDecodeStep(string sourceId, DateTime nowUtc) =>
        _latestDecodeStep.TryGetValue(sourceId, out var entry) && nowUtc - entry.AtUtc < GraceWindow
            ? (entry.P50Ms, entry.P95Ms, entry.FloorMs)
            : null;

    public void SetTokensPerStep(string sourceId, double tokensPerStep, DateTime atUtc) =>
        _latestTokensPerStep[sourceId] = (tokensPerStep, atUtc);

    public double? TryGetTokensPerStep(string sourceId, DateTime nowUtc) =>
        _latestTokensPerStep.TryGetValue(sourceId, out var entry) && nowUtc - entry.AtUtc < GraceWindow
            ? entry.TokensPerStep
            : null;

    public void SetSlots(string sourceId, IReadOnlyList<XenithiumSlot> slots, DateTime atUtc) =>
        _latestSlots[sourceId] = (slots, atUtc);

    public IReadOnlyList<XenithiumSlot>? TryGetSlots(string sourceId, DateTime nowUtc) =>
        _latestSlots.TryGetValue(sourceId, out var entry) && nowUtc - entry.AtUtc < GraceWindow
            ? entry.Slots
            : null;
}
