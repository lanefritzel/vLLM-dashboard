using Dashboard.Core.Abstractions;
using Dashboard.Core.Models;
using Dashboard.Infrastructure.Identity;
using Dashboard.Infrastructure.Persistence.V2;
using Dashboard.Infrastructure.Proxy;
using Dashboard.Infrastructure.Scrapers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dashboard.Web.Metrics;

/// <summary>Keeps one long-lived SSE connection per active Xenithium instance open against
/// <c>GET /xenithium/v1/events</c>, feeding <see cref="IXenithiumLiveTickCache"/> so the normal
/// metrics scrape (<see cref="XenithiumPrometheusSource"/>) can merge in live tok/s (Xenithium
/// Integration doc, section 4.6/12.4). Same rebind-on-a-timer / one-cancellable-loop-per-instance
/// shape as <see cref="InstanceMetricsPollingService"/>, just a push connection instead of a poll
/// -- kept as a separate hosted service rather than folded into that one, since a dropped SSE
/// connection reconnects on its own schedule, unrelated to the metrics poll interval.</summary>
public sealed class XenithiumLiveTickHostedService : IHostedService, IDisposable
{
    private static readonly TimeSpan RebindInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IXenithiumLiveTickCache _cache;
    private readonly XenithiumLiveTickReader _reader;
    private readonly ILogger<XenithiumLiveTickHostedService> _logger;

    private readonly Dictionary<int, CancellationTokenSource> _loops = new();
    private readonly object _lock = new();
    private CancellationTokenSource? _rebindLoopCts;
    private volatile bool _disposed;

    public XenithiumLiveTickHostedService(
        IServiceScopeFactory scopeFactory, IXenithiumLiveTickCache cache, IHttpClientFactory httpFactory,
        ILogger<XenithiumLiveTickHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _cache = cache;
        _reader = new XenithiumLiveTickReader(httpFactory);
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _rebindLoopCts = new CancellationTokenSource();
        _ = Task.Run(() => RebindLoopAsync(_rebindLoopCts.Token));
        _logger.LogInformation("Xenithium live-tick streaming started.");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _rebindLoopCts?.Cancel();
        StopAllLoops();
        _logger.LogInformation("Xenithium live-tick streaming stopped.");
        return Task.CompletedTask;
    }

    private async Task RebindLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await RebindAsync(token);
            try
            {
                await Task.Delay(RebindInterval, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RebindAsync(CancellationToken token)
    {
        if (_disposed) return;

        List<Instance> instances;
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var xenithiumStorageValue = SourceType.Xenithium.ToStorage();
            instances = await db.InstancesV2
                .Where(i => i.IsActive && i.Engine == xenithiumStorageValue)
                .ToListAsync(token);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read V2 instances; keeping existing Xenithium tick streams.");
            return;
        }

        var wanted = instances.ToDictionary(i => i.Id);

        lock (_lock)
        {
            // Stop streams for instances that are gone, deactivated, or no longer Xenithium --
            // never touch one that's still wanted, so a reconnect backoff already in progress
            // isn't restarted on every 15s rebind tick.
            foreach (var id in _loops.Keys.Where(id => !wanted.ContainsKey(id)).ToList())
            {
                _loops[id].Cancel();
                _loops.Remove(id);
            }

            foreach (var instance in instances)
            {
                if (_loops.ContainsKey(instance.Id)) continue;

                var baseUrl = ModelProxyService.BuildInferenceBaseUrl(instance);
                if (baseUrl is null) continue; // no host configured yet -- nothing to connect to

                var sourceId = InstanceSourceId.For(instance.Id);
                var cts = new CancellationTokenSource();
                _loops[instance.Id] = cts;
                _ = Task.Run(() => RunLoopAsync(sourceId, baseUrl, instance.Label, cts.Token));
            }
        }
    }

    private async Task RunLoopAsync(string sourceId, string engineBaseUrl, string label, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await _reader.RunAsync(
                    engineBaseUrl,
                    (tokS, p50Ms, p95Ms, floorMs, tokensPerStep, atUtc) =>
                    {
                        _cache.Set(sourceId, tokS, atUtc);
                        if (p50Ms is not null && p95Ms is not null && floorMs is not null)
                            _cache.SetDecodeStep(sourceId, p50Ms.Value, p95Ms.Value, floorMs.Value, atUtc);
                        if (tokensPerStep is not null)
                            _cache.SetTokensPerStep(sourceId, tokensPerStep.Value, atUtc);
                    },
                    (slots, atUtc) => _cache.SetSlots(sourceId, slots, atUtc),
                    token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Xenithium tick stream for {Label} dropped; reconnecting.", label);
            }

            try
            {
                await Task.Delay(ReconnectDelay, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void StopAllLoops()
    {
        lock (_lock)
        {
            foreach (var cts in _loops.Values)
                cts.Cancel();
            _loops.Clear();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _rebindLoopCts?.Cancel();
        StopAllLoops();
    }
}
