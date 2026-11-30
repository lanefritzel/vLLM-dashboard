using Dashboard.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dashboard.Infrastructure.Visualizer;

/// <summary>Settings for the expert-heat poll (config section "ExpertHeat").</summary>
public sealed class ExpertHeatOptions
{
    /// <summary>Strata's own Experts view polls every 30s, and the profile itself only
    /// changes every <c>every_min</c> minutes -- there is no technical reason to poll more
    /// often than the engine's own UI does (S5 doc section 7).</summary>
    public int PollIntervalSeconds { get; set; } = 30;
}

/// <summary>
/// S5.2: a poller, not a streamer -- Strata answers a GET, it doesn't push a stream, which
/// is why this is its own class rather than a branch inside VisualizerFeedService (whose
/// whole design is "keep one SSE connection open while a browser is watching"). Only polls
/// while at least one browser has joined (same "no viewers, zero extra work" rule), and
/// only rebuilds/sends a frame when saved_at actually changes -- a frame rebuilt every poll
/// for data that moved minutes ago would lie about freshness.
/// </summary>
public sealed class StrataExpertHeatFeedService : IAsyncDisposable
{
    private sealed class Feed
    {
        public readonly HashSet<string> Viewers = new();
        public CancellationTokenSource Cts = new();
        public Task Loop = Task.CompletedTask;
        public VisualizerStatus Status = new("idle");
        public string? LastSnapshot;
        public string? LastSavedAt;
        public long Seq;
    }

    private readonly IExpertHeatEndpointResolver _resolver;
    private readonly IExpertHeatSink _sink;
    private readonly IHttpClientFactory _http;
    private readonly ExpertHeatOptions _options;
    private readonly ILogger<StrataExpertHeatFeedService> _logger;
    private readonly Dictionary<string, Feed> _feeds = new();
    private readonly object _lock = new();
    private bool _disposed;

    public StrataExpertHeatFeedService(
        IExpertHeatEndpointResolver resolver, IExpertHeatSink sink, IHttpClientFactory http,
        IOptions<ExpertHeatOptions> options, ILogger<StrataExpertHeatFeedService> logger)
    {
        _resolver = resolver;
        _sink = sink;
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public (VisualizerStatus Status, string? LastSnapshot) Peek(string sourceId)
    {
        lock (_lock)
            return _feeds.TryGetValue(sourceId, out var f) ? (f.Status, f.LastSnapshot) : (new VisualizerStatus("idle"), null);
    }

    public void Join(string connectionId, string sourceId)
    {
        lock (_lock)
        {
            if (_disposed) return;
            if (!_feeds.TryGetValue(sourceId, out var feed))
            {
                feed = new Feed();
                _feeds[sourceId] = feed;
                var f = feed;
                f.Loop = Task.Run(() => RunAsync(sourceId, f, f.Cts.Token));
            }
            feed.Viewers.Add(connectionId);
        }
    }

    public void Leave(string connectionId, string sourceId)
    {
        lock (_lock)
        {
            if (!_feeds.TryGetValue(sourceId, out var feed)) return;
            feed.Viewers.Remove(connectionId);
            StopIfEmpty(sourceId, feed);
        }
    }

    public void Disconnect(string connectionId)
    {
        lock (_lock)
        {
            foreach (var (sourceId, feed) in _feeds.ToList())
            {
                if (feed.Viewers.Remove(connectionId))
                    StopIfEmpty(sourceId, feed);
            }
        }
    }

    private void StopIfEmpty(string sourceId, Feed feed)
    {
        if (feed.Viewers.Count > 0) return;
        feed.Cts.Cancel();
        _feeds.Remove(sourceId);
    }

    private async Task SetStatusAsync(string sourceId, Feed feed, VisualizerStatus status, CancellationToken ct)
    {
        lock (_lock)
        {
            if (feed.Status == status) return;
            feed.Status = status;
        }
        try { await _sink.SendStatusAsync(sourceId, status, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { _logger.LogDebug(ex, "Expert-heat status push failed for {SourceId}.", sourceId); }
    }

    private async Task RunAsync(string sourceId, Feed feed, CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, _options.PollIntervalSeconds));

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var baseUrl = await _resolver.ResolveBaseUrlAsync(sourceId, ct);
                if (baseUrl is null)
                {
                    await SetStatusAsync(sourceId, feed, new VisualizerStatus("unavailable", "no host configured for this instance"), ct);
                }
                else
                {
                    await SetStatusAsync(sourceId, feed, new VisualizerStatus("connecting"), ct);
                    var profile = await new StrataExpertHeatProbe(baseUrl, _http).ProbeAsync(ct);

                    if (profile.State == ExpertHeatState.NotReachable)
                    {
                        await SetStatusAsync(sourceId, feed, new VisualizerStatus("unavailable", profile.Detail), ct);
                    }
                    else if (profile.State != ExpertHeatState.Available)
                    {
                        // A real, reachable answer (not configured / not saved yet / too
                        // large) -- not a connection failure, so "idle" rather than
                        // "unavailable". The human-facing wording for these states lives
                        // on StrataExpertHeatProbe's own direct callers (S5.1), not here.
                        await SetStatusAsync(sourceId, feed, new VisualizerStatus("idle", profile.Detail), ct);
                    }
                    else
                    {
                        bool changed;
                        lock (_lock) changed = profile.SavedAt != feed.LastSavedAt;
                        if (changed)
                        {
                            var seq = Interlocked.Increment(ref feed.Seq);
                            var json = StrataExpertHeatFrameBuilder.BuildFrameJson(profile, seq);
                            lock (_lock) { feed.LastSnapshot = json; feed.LastSavedAt = profile.SavedAt; }
                            await _sink.SendSnapshotAsync(sourceId, json, ct);
                        }
                        await SetStatusAsync(sourceId, feed, new VisualizerStatus("live"), ct);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Expert-heat poll for {SourceId} failed; will retry.", sourceId);
                try { await SetStatusAsync(sourceId, feed, new VisualizerStatus("unavailable", Short(ex)), ct); }
                catch (OperationCanceledException) { break; }
            }

            try { await Task.Delay(interval, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private static string Short(Exception ex)
    {
        var m = ex.Message;
        return m.Length > 160 ? m[..160] : m;
    }

    public async ValueTask DisposeAsync()
    {
        List<Feed> feeds;
        lock (_lock)
        {
            _disposed = true;
            feeds = _feeds.Values.ToList();
            _feeds.Clear();
        }
        foreach (var f in feeds) f.Cts.Cancel();
        try { await Task.WhenAll(feeds.Select(f => f.Loop)).WaitAsync(TimeSpan.FromSeconds(2)); }
        catch { /* shutting down */ }
    }
}
